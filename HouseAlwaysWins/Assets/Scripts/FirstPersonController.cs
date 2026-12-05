using UnityEngine;
using UnityEngine.InputSystem;

/* First-person movement in the style of Call of Duty: Black Ops 3 Zombies (boots on the ground: no thrust jump, no wall run).

   Keys (the defaults; the player can change them in the Esc menu, see GameSettings and SettingsMenu):
          WASD move   Shift sprint   Space jump   C crouch, or slide when pressed while sprinting
   Controller: left stick move   right stick look   L3 sprint   Cross jump   Circle crouch / slide
          (pushing the left stick part of the way walks slower; sprinting is always full speed)

   How it works: the player has a velocity. On the ground it is pulled toward where the keys point (groundAccel)
   and, when the keys are let go, worn down by friction (groundFriction). In the air it follows the Quake III
   movement code (Call of Duty's engine grew out of that engine). That is what gives:
     - a glide when you let go of the keys, as long or as short as groundFriction makes it
     - speed that carries through a jump, and air strafing: turning while holding a strafe key bends your path
       and can add a little speed ("strafe jumping"). Jump again as you land and you keep the speed.
     - a sprint that lasts sprintSeconds, then needs a rest: nothing for the first moment, a short sprint if
       you go again early, a full one if you wait. Press Sprint once and it stays on until you stop moving
       forward (or hold it, if the player picks "Hold" in the menu). Pressing it again doesn't turn it off.
     - jumps that tire: each jump in a row is lower than the last, down to a little hop, and it takes a few seconds on
       the ground to get the full jump back. Landing from a jump also takes away part of your speed, so hopping
       everywhere is slower than running. A jump out of a slide is the exception: always full height.
     - a view that bobs gently with your steps at a walk. At a sprint the view is steady and the hands swing instead.
     - a slide (tap C while sprinting) that starts fast and runs out, or stops early if you pull back against it.
       It ends in a crouch with the sprint over: press Sprint again to get up and run. Jump out of a slide and
       tap C again to chain straight into the next one.
   Every number is a field below, so the feel can be tuned in the Inspector while the game is playing. */
[RequireComponent(typeof(CharacterController))]
public class FirstPersonController : MonoBehaviour
{
    public Transform cameraPivot;

    [Header("Speeds (metres per second)")]
    public float walkSpeed = 5.5f; //4.5
    public float sprintSpeed = 7f;
    public float crouchSpeed = 3f; //2.9
    [Tooltip("Walking backwards is this much slower.")]
    [Range(0.5f, 1f)] public float backwardScale = 0.8f;
    [Tooltip("Moving sideways is this much slower. Diagonals fall in between, and it applies to sprinting at an angle too. 1 = the same speed in every direction.")]
    [Range(0.4f, 1f)] public float sidewaysSpeed = 0.75f;

    [Header("Look")]
    [Tooltip("Degrees per mouse count at sensitivity 5 in the Esc menu. The player's own setting multiplies this.")]
    public float lookSensitivity = 0.12f;
    [Tooltip("Degrees per second with the right stick pushed all the way, at controller sensitivity 5 in the menu: X is turning, Y is looking up and down.")]
    public Vector2 stickLookSpeed = new Vector2(220f, 130f);

    [Header("Aim assist (controller only; the player can switch it off in the menu)")]
    [Tooltip("How far away a zombie can be and still get aim assist, in metres.")]
    public float assistRange = 28f;
    [Tooltip("The stick starts to slow down when the crosshair is this many degrees from the edge of a zombie's body, and gets slower the nearer it comes.")]
    public float slowStartsAt = 10f;
    [Tooltip("How slow: the stick's speed once the crosshair is on the zombie (0.35 = about a third of normal, 1 = no slow-down).")]
    [Range(0.15f, 1f)] public float slowOnTarget = 0.35f;

    [Header("Starting and stopping")]
    [Tooltip("How quickly you reach full speed and change direction. Higher = snappier. 12 gets to full speed in 1/12 of a second.")]
    public float groundAccel = 12f;
    [Tooltip("How quickly you stop when you let go of the keys. Lower = longer glide, 0 = ice. It doesn't change your top speed. About 8 is a short glide; 30 is a dead stop.")]
    public float groundFriction = 30f; //8
    [Tooltip("Below this speed, friction brakes as if you were going this fast, so you come to a clean stop.")]
    public float stopSpeed = 3.5f; //2.5

    [Header("Jumping")]
    public float gravity = -20f; //-20
    public float jumpHeight = 1f; //1.1
    [Tooltip("How much the keys can change your direction in the air.")]
    public float airAccel = 1f; //1.5
    [Tooltip("The most speed strafe jumping can build up.")]
    public float maxAirSpeed = 9.5f;
    [Tooltip("Pressing jump this long before landing still jumps (lets you chain jumps and keep your speed).")]
    public float jumpBuffer = 0.12f;
    [Tooltip("You can still jump this long after walking off an edge.")]
    public float coyoteTime = 0.1f;

    [Header("Sprint (Shift)")]
    [Tooltip("How long a full sprint lasts.")]
    public float sprintSeconds = 4f;
    [Tooltip("After sprinting, nothing comes back for this long.")]
    public float sprintRechargePause = 0.7f;
    [Tooltip("Then an empty sprint takes this long to fill up again.")]
    public float sprintRechargeSeconds = 3f;
    [Tooltip("After running completely out, you need this much sprint back before you can sprint at all.")]
    public float sprintMinSeconds = 1f;

    [Header("Crouch and slide (C)")]
    public float crouchHeight = 1.1f;
    [Tooltip("How fast the camera moves down and up.")]
    public float crouchLerp = 12f;
    public float slideSpeed = 8.75f;
    [Tooltip("How long a slide lasts. One tap of C gives the whole slide.")]
    public float slideSeconds = 0.8f;
    [Tooltip("A slide chained out of a jump starts at least this fast (a slide from a sprint starts at slideSpeed). Lower = chains run out sooner.")]
    public float chainSlideSpeed = 7.5f;
    [Tooltip("Off: a slide ends the sprint and Sprint has to be pressed again. On: you carry on sprinting after a slide.")]
    public bool sprintResumesAfterSlide = false;
    [Tooltip("Wait this long after a slide before the next one.")]
    public float slideCooldown = 0.35f;
    [Tooltip("How far a slide can be steered with A and D, in degrees per second.")]
    public float slideSteer = 45f;
    [Tooltip("Pulling back against a slide takes this much speed off it every second (metres per second). The slide ends early, crouched, once it is down to crouch speed.")]
    public float slideBrake = 16f;
    [Tooltip("How much of the slide's speed a jump out of it keeps while in the air (1 = all of it).")]
    [Range(0.3f, 1f)] public float slideJumpCarry = 1f;
    [Tooltip("Landing from a jump out of a slide (without chaining): you are slowed to this speed at once...")]
    public float slideLandSpeed = 2.2f;
    [Tooltip("...and ease to a stop over this long, so the stop isn't abrupt. 0 = a dead stop.")]
    public float slideLandGlide = 0.4f;

    [Tooltip("Multiplies Slide Speed and Chain Slide Speed. 1 = as fast as before; 0.9 = a slightly slower slide.")]
    [Range(0.5f, 1.2f)] public float slideSpeedScale = 0.9f;

    [Header("Jump fatigue")]
    [Tooltip("How much each jump tires you (1 = completely). At 0.4 the third jump in a row is already weak and the fourth is the little hop.")]
    [Range(0f, 1f)] public float jumpTirePerJump = 0.4f;
    [Tooltip("Seconds on the ground to get from the little hop back to a full jump.")]
    public float jumpRestSeconds = 3f;
    [Tooltip("The little hop: how high a completely tired jump goes, as a share of Jump Height.")]
    [Range(0.05f, 1f)] public float tiredJumpShare = 0.25f;
    [Tooltip("How much of your speed is left when you land from a jump (1 = all of it, the old behaviour).")]
    [Range(0f, 1f)] public float landSpeedKeep = 0.5f;

    [Header("View bob")]
    public bool viewBob = true;
    [Tooltip("How far the view rises and falls with each step at a walk, in metres.")]
    public float walkBobHeight = 0.03f;
    [Tooltip("...and at a sprint: bigger and quicker.")]
    public float sprintBobHeight = 0.075f;
    [Tooltip("Metres covered per step. Shorter = quicker bobbing.")]
    public float walkStepLength = 1.9f;
    public float sprintStepLength = 1.55f;
    [Tooltip("How far the view tips from side to side with the steps at a sprint, in degrees (a walk uses a third of it).")]
    public float sprintBobRoll = 1.3f;
    [Tooltip("Off: the view stays steady while sprinting and only the hands swing. On: the view bobs at a sprint too.")]
    public bool sprintShakesView = false;

    [Header("Testing")]
    [Tooltip("Shows speed, sprint left and state at the top of the screen.")]
    public bool showDebug;

    public bool IsSprinting { get; private set; }
    public bool IsCrouching { get; private set; }
    public bool IsSliding { get; private set; }
    public bool IsGrounded { get; private set; }
    /// Sprint left, 0 (empty) to 1 (full).
    public float Sprint01 => sprintSeconds > 0f ? Mathf.Clamp01(sprintLeft / sprintSeconds) : 1f;
    /// Horizontal speed in metres per second.
    public float Speed => velocity.magnitude;
    /// The view bob right now: sideways and up/down in metres (the hands use it to sway with the steps).
    public Vector2 Bob { get; private set; }
    /// 0 standing still, about 0.4 at a walk, 1 at a full sprint.
    public float BobStrength { get; private set; }
    /// 0 = fresh legs, 1 = only the little hop is left.
    public float JumpTired => jumpTired;
    public float Pitch => pitch;
    /// Used by PlayerHealth when the player gets up, so the view carries on from where they were looking on the floor.
    public void SetPitch(float degrees) { pitch = Mathf.Clamp(degrees, -85f, 85f); }

    CharacterController cc;
    int assistMask;                 // what can hide a zombie from aim assist
    float assistSlowNow = 1f;       // the slow-down in use, eased so it never snaps
    float pitch;
    Vector3 velocity;               // horizontal only
    float verticalVelocity;
    int solidMask;

    float standHeight, eyeStand, eyeNow;
    Vector3 standCenter;
    bool wantStand;

    float sprintLeft, lastSprintTime = -99f;
    bool sprintSpent;               // ran completely out: needs sprintMinSeconds back first
    bool sprintNeedsRelease;        // ...and (hold style) Shift let go and pressed again
    bool sprintLatched;             // press style: Sprint was pressed and is still wanted
    float sprintLatchTime = -99f;

    float slideBraked;              // speed taken off this slide by pulling back
    float slideTime, slideStartSpeed, nextSlideTime, slideAirTime;
    Vector3 slideDir;
    bool slideQueued;               // C pressed in the air while sprinting or chaining: slide on landing
    bool slideHop;                  // jumped out of a slide: the next slide needs no sprint
    float slideHopLanded = -1f;     // when that jump touched down (the chance to chain lasts a moment longer)
    Vector3 slideHopDir;            // which way that jump was travelling when it landed: a chained slide goes that way
    float landGlideUntil = -1f;     // easing to a stop after that landing, until this time

    float lastJumpPressed = -99f, lastGroundedTime = -99f, landTime = -99f, landDip;
    bool jumped;
    float jumpTired;                // 0 fresh .. 1 worn out
    bool airFromJump;               // in the air because of a jump (not from walking off an edge)
    float steps, bobAmp, bobRoll, eyeX, viewShare = 1f;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        standHeight = cc.height;
        standCenter = cc.center;
        eyeStand = eyeNow = cameraPivot != null ? cameraPivot.localPosition.y : standHeight - 0.2f;
        eyeX = cameraPivot != null ? cameraPivot.localPosition.x : 0f;
        sprintLeft = sprintSeconds;

        // what counts as solid for "is there room to stand up" and "is there floor just below me"
        solidMask = ~0;
        foreach (var n in new[] { "Player", "Projectile", "Interact", "Ignore Raycast" })
        {
            int layer = LayerMask.NameToLayer(n);
            if (layer >= 0) solidMask &= ~(1 << layer);
        }
        assistMask = solidMask;
        int clipLayer = LayerMask.NameToLayer("PlayerClip");
        if (clipLayer >= 0) assistMask &= ~(1 << clipLayer);
    }

    void OnDisable()
    {
        // the player went down: stop dead, so getting back up doesn't carry on an old slide
        velocity = Vector3.zero; verticalVelocity = 0f;
        IsSprinting = false; IsSliding = false; slideQueued = false; sprintLatched = false;
        airFromJump = false; bobAmp = 0f; Bob = Vector2.zero; BobStrength = 0f;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        var mouse = Mouse.current;
        // Esc, the pause menu and taking the mouse back with a click are SettingsMenu's job
        bool playing = Cursor.lockState == CursorLockMode.Locked && !GameSettings.MenuOpen;

        // ---------------------------------------------------------------- look
        if (playing && mouse != null)
        {
            Vector2 look = mouse.delta.ReadValue() * (lookSensitivity * GameSettings.SensitivityScale);
            transform.Rotate(0f, look.x, 0f);
            pitch = Mathf.Clamp(pitch - look.y, -85f, 85f);
        }
        if (playing)
        {
            // the right stick turns at a speed, so it is multiplied by the frame time (the mouse is a distance, so it isn't)
            Vector2 stick = GameSettings.PadLook();
            float wantSlow = GameSettings.UsingGamepad && GameSettings.AimAssist ? AimAssist(stick, dt) : 1f;
            assistSlowNow = Mathf.MoveTowards(assistSlowNow, wantSlow, dt * 5f);
            float slow = assistSlowNow;
            if (stick != Vector2.zero)
            {
                float s = GameSettings.PadSensitivityScale * dt * slow;
                transform.Rotate(0f, stick.x * stickLookSpeed.x * s, 0f);
                pitch = Mathf.Clamp(pitch - stick.y * stickLookSpeed.y * s, -85f, 85f);
            }
        }

        // ---------------------------------------------------------------- keys
        float x = 0f, z = 0f;
        bool shift = false, shiftPressed = false, crouchPressed = false;
        if (playing)
        {
            Vector2 move = GameSettings.Move();             // the move keys and the left stick
            x = move.x; z = move.y;
            shift = GameSettings.Held(GameAction.Sprint);
            shiftPressed = GameSettings.Pressed(GameAction.Sprint);
            crouchPressed = GameSettings.Pressed(GameAction.Crouch);
            if (GameSettings.Pressed(GameAction.Jump)) lastJumpPressed = Time.time;
        }
        Vector3 wishDir = transform.right * x + transform.forward * z;
        if (wishDir.sqrMagnitude > 1f) wishDir.Normalize();
        bool forward = z > 0.3f;

        // does the player want to be sprinting?
        bool holdStyle = GameSettings.HoldToSprint;
        bool wantSprint;
        if (holdStyle)
        {
            if (!shift) sprintNeedsRelease = false;
            wantSprint = shift && !sprintNeedsRelease;
            sprintLatched = false;
        }
        else
        {
            if (shiftPressed && !IsSprinting)
            {
                // one press turns it on. Pressing again while sprinting changes nothing.
                // With too little sprint left the press does nothing.
                sprintLatched = sprintLeft > (sprintSpent ? sprintMinSeconds : 0.05f);
                sprintLatchTime = Time.time;
            }
            // it stays on while you keep moving forward; Shift may be pressed a moment before W
            if (sprintLatched && !forward && Time.time - sprintLatchTime > 0.3f) sprintLatched = false;
            wantSprint = sprintLatched;
        }

        bool grounded = IsGrounded;
        if (grounded) lastGroundedTime = Time.time;
        // tired legs only rest on the ground
        if (grounded && jumpTired > 0f) jumpTired = Mathf.MoveTowards(jumpTired, 0f, dt / Mathf.Max(0.1f, jumpRestSeconds));

        // ---------------------------------------------------------------- crouch and slide (C)
        if (crouchPressed && !IsSliding)
        {
            // a slide comes out of a sprint, or out of a jump that came out of a slide (a chain)
            bool canSlide = IsSprinting || slideHop;
            bool fastEnough = slideHop || velocity.magnitude > walkSpeed * 0.9f;     // a chain needs no speed: landing took it away
            if (canSlide && grounded && fastEnough && Time.time >= nextSlideTime) StartSlide();
            else if (canSlide && !grounded) slideQueued = true;             // slide as soon as you land
            else if (IsCrouching) wantStand = true;
            else { IsCrouching = true; wantStand = false; IsSprinting = false; sprintLatched = false; }
        }
        if (slideQueued && !(IsSprinting || slideHop)) slideQueued = false;

        // ---------------------------------------------------------------- sprint (Shift)
        if (IsSprinting && (!wantSprint || !forward || IsSliding)) IsSprinting = false;
        if (!IsSprinting && !IsSliding && wantSprint && forward && grounded
            && sprintLeft > (sprintSpent ? sprintMinSeconds : 0.05f))
        {
            // from a crouch, Shift has to be pressed fresh
            // (wantStand: a slide just ended, so the player is already on the way up)
            if (IsCrouching && (shiftPressed || wantStand) && CanStand()) { IsCrouching = false; wantStand = false; }
            if (!IsCrouching) IsSprinting = true;
            else sprintLatched = false;
        }
        if (IsSprinting)
        {
            sprintLeft -= dt;
            lastSprintTime = Time.time;
            if (sprintLeft <= 0f) { sprintLeft = 0f; IsSprinting = false; sprintSpent = true; sprintNeedsRelease = true; sprintLatched = false; }
        }
        else if (IsSliding) lastSprintTime = Time.time;
        else if (Time.time - lastSprintTime >= sprintRechargePause && sprintLeft < sprintSeconds)
        {
            sprintLeft = Mathf.Min(sprintSeconds, sprintLeft + dt * sprintSeconds / Mathf.Max(0.1f, sprintRechargeSeconds));
            if (sprintLeft >= sprintMinSeconds) sprintSpent = false;
        }

        // ---------------------------------------------------------------- jump (Space)
        jumped = false;
        bool jumpWanted = Time.time - lastJumpPressed <= jumpBuffer;
        bool canJump = grounded || (Time.time - lastGroundedTime <= coyoteTime && verticalVelocity <= 0f);
        if (jumpWanted && canJump)
        {
            lastJumpPressed = -99f;
            if (IsCrouching && !IsSliding) wantStand = true;                // from a crouch, Space just stands you up
            else
            {
                bool fromSlide = IsSliding;
                if (IsSliding)
                {
                    // slide-jump: the speed carries through the air, and you stand up into the jump
                    EndSlide(true); slideHop = true; slideHopLanded = -1f; slideHopDir = Vector3.zero;
                    velocity *= slideJumpCarry;
                }
                // each ordinary jump in a row is lower, down to a little hop.
                // A jump out of a slide is always full height and doesn't tire the legs.
                float share = fromSlide ? 1f : Mathf.Lerp(1f, tiredJumpShare, jumpTired);
                verticalVelocity = Mathf.Sqrt(jumpHeight * share * -2f * gravity);
                if (!fromSlide) jumpTired = Mathf.Clamp01(jumpTired + jumpTirePerJump);
                jumped = true; airFromJump = true; grounded = false; lastGroundedTime = -99f;
            }
        }
        if (wantStand && !IsSliding && CanStand()) { IsCrouching = false; wantStand = false; }

        // after a slide-jump lands there is a moment to tap C and chain; after that the chance is gone
        if (slideHop && grounded)
        {
            if (slideHopLanded < 0f) slideHopLanded = Time.time;
            else if (Time.time - slideHopLanded > 0.25f) slideHop = false;
        }

        // ---------------------------------------------------------------- horizontal velocity
        if (IsSliding)
        {
            slideTime += dt;
            slideAirTime = grounded ? 0f : slideAirTime + dt;
            float k = Mathf.Clamp01(slideTime / Mathf.Max(0.05f, slideSeconds));
            float speed = Mathf.Lerp(slideStartSpeed, walkSpeed, k * k);    // holds its speed, then runs out
            // pulling back against the slide (S, or the stick toward you) brakes it
            float against = wishDir.sqrMagnitude > 0.01f ? -Vector3.Dot(wishDir, slideDir) : 0f;
            if (against > 0.25f) slideBraked += slideBrake * against * dt;
            speed -= slideBraked;
            bool brakedOut = slideBraked > 0f && speed <= crouchSpeed;
            if (brakedOut) speed = crouchSpeed;
            if (Mathf.Abs(x) > 0.1f)
                slideDir = Vector3.RotateTowards(slideDir, transform.right * Mathf.Sign(x), slideSteer * Mathf.Abs(x) * Mathf.Deg2Rad * dt, 0f);
            velocity = slideDir * speed;
            if (k >= 1f || slideAirTime > 0.2f || brakedOut) EndSlide(false);
        }
        else if (grounded)
        {
            float wishSpeed = IsSprinting ? sprintSpeed : IsCrouching ? crouchSpeed : walkSpeed;
            // Slower sideways and backwards than forwards, blended smoothly through the diagonals (an oval, not a circle):
            // straight ahead is full speed, straight sideways is sidewaysSpeed, straight back is backwardScale.
            float len = Mathf.Sqrt(x * x + z * z);
            if (len > 0.01f)
            {
                float along = z / len * (z < 0f && !IsSprinting ? backwardScale : 1f), across = x / len * sidewaysSpeed;
                wishSpeed *= Mathf.Sqrt(along * along + across * across);
            }
            // a sprint is full speed however far the stick is pushed
            Vector3 groundDir = IsSprinting && wishDir.sqrMagnitude > 1e-4f ? wishDir.normalized : wishDir;
            // keys down: pull the velocity toward where they point. Keys up: friction brings it to a stop.
            // (Friction only acts when the keys are up, so it sets how long the glide is and nothing else.)
            if (wishDir.sqrMagnitude > 1e-4f)
                { velocity = Vector3.MoveTowards(velocity, groundDir * wishSpeed, groundAccel * wishSpeed * dt); landGlideUntil = -1f; }
            else if (Time.time < landGlideUntil)        // the short drift after landing from a slide-jump
                velocity = Vector3.MoveTowards(velocity, Vector3.zero, slideLandSpeed / Mathf.Max(0.05f, slideLandGlide) * dt);
            else Friction(dt);
        }
        else
        {
            // in the air: no friction, so the speed you jumped with carries. The keys can only add speed in a
            // direction you aren't already moving fast in, which is what makes turning with a strafe key work.
            float wishSpeed = IsSprinting ? sprintSpeed : walkSpeed;
            float push = wishDir.magnitude;                 // under 1 when the stick is only part of the way over
            if (push > 1e-2f) Accelerate(wishDir / push, wishSpeed * push, airAccel, dt);
            float cap = Mathf.Max(maxAirSpeed, sprintSpeed);
            if (velocity.sqrMagnitude > cap * cap) velocity = velocity.normalized * cap;
        }

        // ---------------------------------------------------------------- move
        if (grounded && verticalVelocity < 0f) verticalVelocity = -2f;      // keeps the feet pressed to the floor
        verticalVelocity += gravity * dt;
        SetHeight(IsCrouching ? crouchHeight : standHeight);

        float fallSpeed = verticalVelocity;
        var flags = cc.Move((velocity + Vector3.up * verticalVelocity) * dt);
        bool nowGrounded = cc.isGrounded;

        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
        if ((flags & CollisionFlags.Sides) != 0)
        {
            // ran into something: keep only the speed that actually happened, so it isn't stored up against a wall
            Vector3 actual = cc.velocity; actual.y = 0f;
            if (actual.sqrMagnitude < velocity.sqrMagnitude) velocity = actual;
            if (IsSliding && actual.magnitude < crouchSpeed) EndSlide(false);
        }
        if (grounded && !nowGrounded && !jumped && verticalVelocity <= 0f) nowGrounded = SnapToGround();

        if (nowGrounded && !IsGrounded)
        {
            // landed
            if (fallSpeed < -4f) { landTime = Time.time; landDip = Mathf.Clamp((-fallSpeed - 4f) * 0.012f, 0.02f, 0.12f); }
            if (slideHop && velocity.sqrMagnitude > 0.25f) slideHopDir = velocity.normalized;
            if (slideQueued && (slideHop || velocity.magnitude > walkSpeed * 0.9f) && Time.time >= nextSlideTime) StartSlide();
            else if (slideHop)
            {
                // Landed from a jump out of a slide without chaining: no skating on. With a move key held it is walking
                // speed; with the keys up it drops to a slow drift that eases to a stop (see the ground code).
                bool moving = wishDir.sqrMagnitude > 1e-4f;
                velocity = Vector3.ClampMagnitude(velocity, moving ? walkSpeed : (slideLandGlide > 0f ? slideLandSpeed : 0f));
                if (!moving && slideLandGlide > 0f) landGlideUntil = Time.time + slideLandGlide;
            }
            // landing from a jump takes speed away (a slide chained out of the jump keeps its own)
            if (airFromJump && !IsSliding) velocity *= landSpeedKeep;
            airFromJump = false;
            slideQueued = false;
        }
        IsGrounded = nowGrounded;

        // ---------------------------------------------------------------- camera
        if (cameraPivot != null)
        {
            float target = IsCrouching ? eyeStand - (standHeight - crouchHeight) : eyeStand;
            eyeNow = Mathf.Lerp(eyeNow, target, 1f - Mathf.Exp(-crouchLerp * dt));
            float sinceLand = Time.time - landTime;
            float dip = sinceLand < 0.25f ? landDip * Mathf.Sin(sinceLand / 0.25f * Mathf.PI) : 0f;

            // the bob: one rise and fall per step, a sway to the side every other step, and a slight tip with it.
            // It follows the distance covered, so it keeps time with the feet at any speed.
            float speedNow = velocity.magnitude;
            bool stepping = viewBob && IsGrounded && !IsSliding && speedNow > 0.6f;
            float run = Mathf.InverseLerp(walkSpeed, sprintSpeed, speedNow);
            if (!IsSprinting) run = 0f;
            float wantAmp = stepping ? Mathf.Lerp(walkBobHeight * Mathf.Clamp01(speedNow / Mathf.Max(0.1f, walkSpeed)) * (IsCrouching ? 0.6f : 1f), sprintBobHeight, run) : 0f;
            bobAmp = Mathf.Lerp(bobAmp, wantAmp, 1f - Mathf.Exp(-(stepping ? 9f : 7f) * dt));
            bobRoll = Mathf.Lerp(bobRoll, stepping ? Mathf.Lerp(sprintBobRoll / 3f, sprintBobRoll, run) : 0f, 1f - Mathf.Exp(-8f * dt));
            if (stepping) steps += speedNow * dt / Mathf.Max(0.3f, Mathf.Lerp(walkStepLength, sprintStepLength, run));
            float up = Mathf.Sin(steps * 2f * Mathf.PI), side = Mathf.Sin(steps * Mathf.PI);
            Bob = new Vector2(side * bobAmp * 0.55f, up * bobAmp);
            BobStrength = sprintBobHeight > 0f ? Mathf.Clamp01(bobAmp / sprintBobHeight) : 0f;

            var lp = cameraPivot.localPosition;
            // The view itself only bobs at a walk: at a sprint it stays steady (no screen shake) and only the hands move.
            viewShare = Mathf.Lerp(viewShare, sprintShakesView || !IsSprinting ? 1f : 0f, 1f - Mathf.Exp(-10f * dt));
            cameraPivot.localPosition = new Vector3(eyeX + Bob.x * viewShare, eyeNow - dip + Bob.y * viewShare, lp.z);
            cameraPivot.localEulerAngles = new Vector3(pitch, 0f, -side * bobRoll * viewShare);
        }
    }

    // Aim assist for the controller. Finds the zombie nearest the crosshair that the player can actually see, and
    //   - returns how much to slow the stick down (1 = not at all). The slow-down starts as the crosshair comes near
    //     the zombie's body (slowStartsAt degrees from its edge), deepens as it closes in, and is strongest on the body.
    //     It is measured to the whole body, feet to head, so it works the same up close and far away.
    // It only ever slows the stick. It never turns the view or follows a zombie (David, 2026-12-03: no tracking).
    // The mouse never gets any of this: the caller only asks while the controller is the device in use.
    float AimAssist(Vector2 lookStick, float dt)
    {
        var director = ZombieDirector.Instance;
        if (director == null || cameraPivot == null) return 1f;
        if (PlayerHealth.Instance != null && !PlayerHealth.Instance.CanAct) return 1f;
        Vector3 eye = cameraPivot.position;
        float yaw = transform.eulerAngles.y;
        Vector3 fwd = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
        float flatLen = new Vector2(fwd.x, fwd.z).magnitude;

        // the zombie whose body is nearest the crosshair: bestEdge is how many degrees the crosshair is from its edge (0 = on it)
        CasinoZombie best = null; float bestEdge = slowStartsAt; Vector3 bestTo = Vector3.zero;
        var zombies = director.Zombies;
        for (int i = 0; i < zombies.Count; i++)
        {
            var z = zombies[i];
            if (z == null || !z.IsAlive) continue;
            Vector3 chest = z.AimPoint;
            float dist = Vector3.Distance(chest, eye);
            if (dist < 0.5f || dist > assistRange) continue;
            // the point on its body (a line from feet to head) that the crosshair passes closest to
            z.Body(out float bottom, out float top, out float radius);
            float flat = new Vector2(chest.x - eye.x, chest.z - eye.z).magnitude;
            float aimY = flatLen > 0.05f ? eye.y + fwd.y / flatLen * flat : chest.y;
            Vector3 near = new Vector3(chest.x, Mathf.Clamp(aimY, bottom + 0.1f, top), chest.z);
            float edge = Mathf.Max(0f, Vector3.Angle(fwd, near - eye) - Mathf.Atan2(radius, Mathf.Max(0.5f, flat)) * Mathf.Rad2Deg);
            if (edge < bestEdge) { bestEdge = edge; best = z; bestTo = chest - eye; }
        }
        if (best == null) return 1f;
        // nothing solid in between (other zombies don't count as cover)
        if (Physics.Linecast(eye, eye + bestTo, out var hit, assistMask, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<CasinoZombie>() == null) return 1f;

        if (slowStartsAt <= 0f || bestEdge >= slowStartsAt) return 1f;
        float closeness = 1f - bestEdge / slowStartsAt;                     // 0 at the start of the zone, 1 on the body
        return Mathf.Lerp(1f, slowOnTarget, Mathf.SmoothStep(0f, 1f, closeness));
    }

    // Quake III's PM_Accelerate, used in the air: push the velocity toward wishDir, but never past wishSpeed along that direction.
    void Accelerate(Vector3 wishDir, float wishSpeed, float accel, float dt)
    {
        if (wishDir.sqrMagnitude < 1e-4f) return;
        float add = wishSpeed - Vector3.Dot(velocity, wishDir);
        if (add <= 0f) return;
        velocity += wishDir * Mathf.Min(accel * wishSpeed * dt, add);
    }

    // Quake III's PM_Friction, used when the keys are let go: lose a share of the speed every second, and at least stopSpeed's worth, so it ends at zero.
    void Friction(float dt)
    {
        float speed = velocity.magnitude;
        if (speed < 0.05f) { velocity = Vector3.zero; return; }
        float drop = Mathf.Max(speed, stopSpeed) * groundFriction * dt;
        velocity *= Mathf.Max(speed - drop, 0f) / speed;
    }

    void StartSlide()
    {
        // from a sprint the slide gets its burst of speed; chained out of a jump it keeps the speed you landed with
        float speed = velocity.magnitude;
        slideStartSpeed = IsSprinting ? Mathf.Max(speed, slideSpeed * slideSpeedScale) : Mathf.Max(speed, chainSlideSpeed * slideSpeedScale);
        slideDir = speed > 0.5f ? velocity / speed : (slideHop && slideHopDir != Vector3.zero ? slideHopDir : transform.forward);

        IsSliding = true; IsSprinting = false; IsCrouching = true; wantStand = false;
        slideQueued = false; slideHop = false;
        slideTime = 0f; slideAirTime = 0f; slideBraked = 0f;
        lastSprintTime = Time.time;
        if (!sprintResumesAfterSlide)
        {
            sprintLatched = false;          // press style: Sprint has to be pressed again
            sprintNeedsRelease = true;      // hold style: Sprint has to be let go and pressed again
        }
    }

    // A slide ends in a crouch, with the sprint over: Sprint has to be pressed again (pressing it during the slide
    // doesn't count), and C or Jump stands you up. Jumping out of a slide is the exception: you stand up into the
    // jump, and tapping C in the air or just after landing chains the next slide.
    void EndSlide(bool standUp)
    {
        if (!IsSliding) return;
        IsSliding = false;
        nextSlideTime = Time.time + slideCooldown;
        wantStand = standUp;
        if (!standUp && !sprintResumesAfterSlide) { sprintLatched = false; sprintNeedsRelease = true; }
    }

    void SetHeight(float h)
    {
        if (Mathf.Abs(cc.height - h) < 0.001f) return;
        cc.height = h;
        cc.center = new Vector3(standCenter.x, standCenter.y - (standHeight - h) * 0.5f, standCenter.z);   // feet stay put
    }

    Vector3 Feet => transform.TransformPoint(standCenter) - Vector3.up * (standHeight * 0.5f);

    // Is the space between the crouched head and the standing head empty?
    bool CanStand()
    {
        float r = cc.radius * 0.95f;
        Vector3 feet = Feet;
        return !Physics.CheckCapsule(feet + Vector3.up * (crouchHeight - r + 0.05f), feet + Vector3.up * (standHeight - r),
                                     r, solidMask, QueryTriggerInteraction.Ignore);
    }

    // Walking down stairs or a ramp at speed, the body leaves the floor for a frame. If floor is right below, drop onto it
    // so that frame doesn't count as being in the air.
    bool SnapToGround()
    {
        float r = cc.radius * 0.9f;
        Vector3 from = Feet + Vector3.up * (r + 0.05f);
        if (!Physics.SphereCast(from, r, Vector3.down, out var hit, cc.stepOffset + 0.05f, solidMask, QueryTriggerInteraction.Ignore)) return false;
        if (Vector3.Angle(hit.normal, Vector3.up) > cc.slopeLimit) return false;
        cc.Move(Vector3.down * (hit.distance + 0.02f));
        return cc.isGrounded;
    }

    void OnGUI()
    {
        if (!showDebug) return;
        string state = IsSliding ? "slide" : IsSprinting ? "sprint" : IsCrouching ? "crouch" : IsGrounded ? "walk" : "air";
        GUI.Label(new Rect(Screen.width * 0.5f - 160f, 8f, 320f, 24f),
                  $"speed {Speed:0.0} m/s   sprint {sprintLeft:0.0}/{sprintSeconds:0.0} s   {state}");
    }
}
