using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace KeepWhatYouPickUp.Core;

// What a hero carried when the mission equipped him, and the hero set it came from. Index = weapon slot 0..3.
internal sealed class HeroLoadout
{
    private readonly bool _sharedSet;

    internal HeroLoadout(Equipment target, EquipmentElement[] start, EquipmentElement[] own)
    {
        Target = target;
        Start = start;
        Own = own;
        // Heroes without their own stealth set all share this one.
        _sharedSet = target == Campaign.Current.DefaultStealthEquipment;
    }

    internal Equipment Target { get; }

    // As carried in the mission. Other mods may give it another modifier than the hero's own item has.
    internal EquipmentElement[] Start { get; }

    // As in the hero set at that moment: this is what gets written back.
    internal EquipmentElement[] Own { get; }

    // The set must not be written: it is shared, or a trade screen changed it during the mission.
    internal bool IsStoreOnly
    {
        get
        {
            if (_sharedSet) return true;
            for (int i = 0; i < Own.Length; i++)
                if (!EquipmentPersistence.IsSame(Target[i], Own[i])) return true;
            return false;
        }
    }

    internal int IndexOfStart(EquipmentElement item)
    {
        for (int i = 0; i < Start.Length; i++)
            if (!Start[i].IsEmpty && EquipmentPersistence.IsSame(Start[i], item)) return i;
        return -1;
    }
}
