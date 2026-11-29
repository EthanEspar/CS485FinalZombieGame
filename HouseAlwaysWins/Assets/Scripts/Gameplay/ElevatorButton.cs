using UnityEngine;

// A button the player presses (E) to use the elevator.
//  Inside       - the button in the car: sends the car to the other floor (down from the top, up from the bottom).
//  CallTop      - the call button beside the top (showroom) doors.
//  CallBottom   - the call button beside the bottom (theater foyer) doors.
public class ElevatorButton : MonoBehaviour, IInteractable
{
    public enum Kind { Inside, CallTop, CallBottom }
    public Kind kind = Kind.Inside;
    public ElevatorController elevator;

    void Awake()
    {
        if (elevator == null) elevator = FindAnyObjectByType<ElevatorController>();
    }

    public string GetPrompt(PlayerInteractor who)
    {
        if (elevator == null) return null;
        if (elevator.IsBusy) return "Elevator is moving";
        switch (kind)
        {
            case Kind.Inside: return elevator.IsAtTop ? "Press E to go down" : "Press E to go up";
            case Kind.CallTop: return elevator.IsAtTop ? null : "Press E to call the elevator";
            default: return elevator.IsAtTop ? "Press E to call the elevator" : null;
        }
    }

    public bool CanInteract(PlayerInteractor who)
    {
        if (elevator == null || elevator.IsBusy) return false;
        switch (kind)
        {
            case Kind.Inside: return true;
            case Kind.CallTop: return !elevator.IsAtTop;
            default: return elevator.IsAtTop;
        }
    }

    public void Interact(PlayerInteractor who)
    {
        if (!CanInteract(who)) return;
        if (kind == Kind.Inside) elevator.SendToOtherFloor();
        else elevator.Call(kind == Kind.CallTop);
    }
}
