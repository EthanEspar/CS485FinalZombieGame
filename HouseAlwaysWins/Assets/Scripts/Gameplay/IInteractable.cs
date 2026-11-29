// Anything the player can look at and press E on (buttons, buyable doors and debris, quest parts, ...).
public interface IInteractable
{
    string GetPrompt(PlayerInteractor who);
    bool CanInteract(PlayerInteractor who);
    void Interact(PlayerInteractor who);
}

// Things the player has to keep E held on (repairing a barrier, rebuilding the slot machine).
public interface IHoldInteractable : IInteractable
{
    float HoldSeconds { get; }
}
