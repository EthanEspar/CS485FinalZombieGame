// Anything the player can look at and press F on (buttons, buyable doors and debris, quest parts, ...).
public interface IInteractable
{
    string GetPrompt(PlayerInteractor who);
    bool CanInteract(PlayerInteractor who);
    void Interact(PlayerInteractor who);
}

// Things the player has to keep F held on (repairing a barrier, rebuilding the slot machine).
public interface IHoldInteractable : IInteractable
{
    float HoldSeconds { get; }
}

// Things that cost points. When F is pressed on one the player can't pay for, PlayerInteractor plays the "can't afford" sound.
// (Those things say no in CanInteract, so their Interact is never called and couldn't play it themselves.)
public interface IBuyable
{
    bool TooExpensive(PlayerInteractor who);
}
