using UnityEngine;

/* A perk machine: look at it and press F to buy its perk.
   Medic: gives one self-revive, and the machine
   runs dry after a set number of buys. */
public class PerkMachine : MonoBehaviour, IInteractable
{
    public Perk perk;
    public int cost = 2500;
    [Tooltip("How many times it can be bought in one game. 0 = no limit.")]
    public int maxBuys = 0;
    [Tooltip("Switched off when the machine has run dry (its screen glow, its light).")]
    public GameObject[] offWhenEmpty;
    public AudioClip buySound;

    int buys;
    bool Empty => maxBuys > 0 && buys >= maxBuys;

    bool AlreadyHas(PlayerPerks p) => perk == Perk.Medic ? p.SelfRevives > 0 : p.Owns(perk);

    public string GetPrompt(PlayerInteractor who)
    {
        var p = PlayerPerks.Instance;
        string n = PlayerPerks.Name(perk);
        if (p == null) return null;
        if (Empty) return n + " is empty";
        if (AlreadyHas(p)) return perk == Perk.Medic ? "You already have a self-revive" : "You already have " + n;
        return $"Press F for {n}: {PlayerPerks.Effect(perk)} [Cost: {cost}]";
    }

    public bool CanInteract(PlayerInteractor who)
    {
        var p = PlayerPerks.Instance;
        return p != null && !Empty && !AlreadyHas(p);
    }

    public void Interact(PlayerInteractor who)
    {
        var p = PlayerPerks.Instance; var pts = PlayerPoints.Instance;
        if (p == null || Empty || AlreadyHas(p)) return;
        if (pts != null && !pts.TrySpend(cost)) { HudToast.Show("Not enough points", 1.5f); return; }
        buys++;
        p.Give(perk);
        HudToast.Show(PlayerPerks.Name(perk), 2f);
        if (buySound != null) AudioSource.PlayClipAtPoint(buySound, transform.position);
        if (Empty && offWhenEmpty != null)
            foreach (var go in offWhenEmpty) if (go != null) go.SetActive(false);
    }
}
