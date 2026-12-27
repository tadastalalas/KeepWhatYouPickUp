using System.Collections.Generic;
using KeepWhatYouPickUp.Data;
using KeepWhatYouPickUp.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace KeepWhatYouPickUp.Core;

// KWYPU-FEATURE: rules facade: which heroes keep pickups, skill/civilian/stealth checks, writing kept weapons to the hero | gate: setting:Enabled + setting:Scope
internal static class EquipmentPersistence
{
    internal const int WeaponSlotCount = (int)EquipmentIndex.ExtraWeaponSlot;

    internal static bool IsEnforced => ModSettings.EnforceSkillRequirement;

    internal static bool IsEligible(Agent agent, out Hero hero)
    {
        if (!TryGetHero(agent, out hero) || !ModSettings.Enabled) return false;
        return ModSettings.Scope switch
        {
            HeroScope.PlayerOnly => hero == Hero.MainHero,
            HeroScope.PlayerAndClan => hero == Hero.MainHero || hero.Clan == Clan.PlayerClan,
            _ => true,
        };
    }

    internal static bool TryGetHero(Agent agent, out Hero hero)
    {
        hero = null;
        if (agent?.Equipment == null || !agent.IsHero || Campaign.Current == null) return false;
        hero = (agent.Character as CharacterObject)?.HeroObject;
        // IsAlive guard: dead heroes resolve BattleEquipment to the shared DeadBattleEquipment.
        return hero != null && hero.IsAlive;
    }

    // Null = the hero wears something else than his own sets (tournament, arena, disguise): nothing is ever written back.
    // useLive: the agent was equipped just now, so his slots show what he starts with.
    internal static HeroLoadout Capture(Agent agent, Hero hero, bool useLive)
    {
        Equipment spawn = agent.SpawnEquipment;
        Equipment target = spawn == null ? null : ResolveTarget(spawn, hero);
        if (target == null)
        {
            if (ModSettings.LoggingEnabled) KwypuLog.Debug($"Capture hero={hero.Name}: spawn gear matches no hero set");
            return null;
        }
        EquipmentElement[] start = new EquipmentElement[WeaponSlotCount];
        EquipmentElement[] own = new EquipmentElement[WeaponSlotCount];
        for (int i = 0; i < WeaponSlotCount; i++)
        {
            own[i] = target[i];
            start[i] = useLive ? ToElement(agent.Equipment[i]) : spawn[i];
            if (start[i].IsEmpty || start[i].Item == own[i].Item) continue;
            if (ModSettings.LoggingEnabled) KwypuLog.Debug($"Capture hero={hero.Name}: slot {i} starts with {start[i].Item.StringId}, not the hero's own item");
            return null;
        }
        return new HeroLoadout(target, start, own);
    }

    // Counts items instead of comparing slot by slot, so an own weapon that changed slots is never doubled or lost.
    // drops = own items the hero dropped while alive and did not pick back up.
    // kept = picked-up items written to the hero's set; stored = items for the party inventory.
    // Returns true when the hero set was changed or something has to be stored.
    internal static bool Apply(HeroLoadout loadout, Agent agent, Hero hero, EquipmentElement[] snapshot, bool useSnapshotForEmpty,
        List<EquipmentElement> drops, List<EquipmentElement> kept, List<EquipmentElement> stored)
    {
        EquipmentElement[] start = loadout.Start;
        EquipmentElement[] own = loadout.Own;
        EquipmentElement[] final = new EquipmentElement[WeaponSlotCount];
        for (int i = 0; i < WeaponSlotCount; i++)
        {
            MissionWeapon w = agent.Equipment[i];
            final[i] = !w.IsEmpty || !useSnapshotForEmpty ? Usable(w)
                : snapshot != null ? snapshot[i]
                : start[i];
        }

        int[] ownIndex = MatchOwn(final, start, out bool[] stillCarried);

        if (loadout.IsStoreOnly)
        {
            for (int i = 0; i < WeaponSlotCount; i++)
                if (!final[i].IsEmpty && ownIndex[i] < 0) stored.Add(final[i]);
            return stored.Count > 0;
        }

        EquipmentElement[] result = new EquipmentElement[WeaponSlotCount];
        for (int i = 0; i < WeaponSlotCount; i++)
            if (ownIndex[i] >= 0) result[i] = own[ownIndex[i]];

        // Quest items and items the mission never handed out always stay.
        for (int i = 0; i < WeaponSlotCount; i++)
            if (!stillCarried[i] && IsProtected(start[i], own[i]) && !Place(result, own[i], i)) stored.Add(own[i]);

        // No inventory to move unusable pickups to (AI hero without a party): the hero keeps them equipped instead.
        bool canStore = StorageFor(hero) != null;
        for (int i = 0; i < WeaponSlotCount; i++)
        {
            if (final[i].IsEmpty || ownIndex[i] >= 0) continue;
            if ((!canStore || CanUse(loadout.Target, final[i].Item, agent.Character)) && Place(result, final[i], i)) kept.Add(final[i]);
            else stored.Add(final[i]);
        }

        // Neither carried nor dropped: a broken shield or used-up throwing weapons/ammo. Vanilla gives those back.
        for (int i = 0; i < WeaponSlotCount; i++)
        {
            if (stillCarried[i] || own[i].IsEmpty || IsProtected(start[i], own[i])) continue;
            if (TakeMatch(drops, start[i]) || IsLostWhenSpent(own[i].Item)) continue;
            if (!Place(result, own[i], i)) stored.Add(own[i]);
        }

        bool changed = stored.Count > 0;
        for (int i = 0; i < WeaponSlotCount; i++)
        {
            if (IsSame(loadout.Target[i], result[i])) continue;
            loadout.Target.AddEquipmentToSlotWithoutAgent((EquipmentIndex)i, result[i]);
            changed = true;
        }
        return changed;
    }

    internal static void Store(Hero hero, List<EquipmentElement> items)
    {
        if (items.Count == 0) return;
        ItemRoster roster = StorageFor(hero);
        if (roster == null)
        {
            if (ModSettings.LoggingEnabled) KwypuLog.Debug($"Store skip hero={hero.Name}: no party roster for {items.Count} item(s)");
            return;
        }
        for (int i = 0; i < items.Count; i++) roster.AddToCounts(items[i], 1);
    }

    internal static bool IsCivilianBlocked(Equipment target, ItemObject item) => target.IsCivilian && !item.IsCivilian;

    // Same rule as the vanilla inventory screen.
    internal static bool IsStealthBlocked(Equipment target, ItemObject item) => target.IsStealth && !item.IsStealthItem;

    internal static bool MeetsSkill(BasicCharacterObject c, ItemObject item)
    {
        SkillObject skill = item.RelevantSkill;
        return skill == null || item.Difficulty <= 0 || c == null || c.GetSkillValue(skill) >= item.Difficulty;
    }

    internal static bool IsSame(EquipmentElement a, EquipmentElement b) => a.Item == b.Item && a.ItemModifier == b.ItemModifier;

    internal static EquipmentElement ToElement(MissionWeapon w) => w.IsEmpty ? EquipmentElement.Invalid : new EquipmentElement(w.Item, w.ItemModifier);

    // An empty quiver stays in its slot, unlike used-up javelins: it counts as gone when spent ammo is lost.
    internal static EquipmentElement Usable(MissionWeapon w) =>
        !w.IsEmpty && w.IsAnyConsumable() && w.Amount <= 0 && IsLostWhenSpent(w.Item) ? EquipmentElement.Invalid : ToElement(w);

    internal static bool TakeMatch(List<EquipmentElement> list, EquipmentElement item)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (!IsSame(list[i], item)) continue;
            list.RemoveAt(i);
            return true;
        }
        return false;
    }

    private static ItemRoster StorageFor(Hero hero) =>
        (hero.PartyBelongedTo ?? (hero.Clan == Clan.PlayerClan ? MobileParty.MainParty : null))?.ItemRoster;

    private static bool CanUse(Equipment target, ItemObject item, BasicCharacterObject character) =>
        (!IsEnforced || MeetsSkill(character, item))
        && !IsCivilianBlocked(target, item)
        && !IsStealthBlocked(target, item);

    private static bool IsLostWhenSpent(ItemObject item) => item.ItemType switch
    {
        ItemObject.ItemTypeEnum.Shield => ModSettings.LoseBrokenShields,
        ItemObject.ItemTypeEnum.Thrown => ModSettings.LoseSpentWeapons,
        ItemObject.ItemTypeEnum.Arrows or ItemObject.ItemTypeEnum.Bolts
            or ItemObject.ItemTypeEnum.SlingStones or ItemObject.ItemTypeEnum.Bullets => ModSettings.LoseSpentAmmo,
        _ => false,
    };

    private static bool IsProtected(EquipmentElement start, EquipmentElement own) => !own.IsEmpty && (start.IsEmpty || own.IsQuestItem);

    // For each final slot the index of the hero's own item in it, or -1. The same slot is tried first.
    private static int[] MatchOwn(EquipmentElement[] final, EquipmentElement[] start, out bool[] stillCarried)
    {
        int[] ownIndex = new int[WeaponSlotCount];
        stillCarried = new bool[WeaponSlotCount];
        for (int i = 0; i < WeaponSlotCount; i++)
        {
            stillCarried[i] = !final[i].IsEmpty && IsSame(final[i], start[i]);
            ownIndex[i] = stillCarried[i] ? i : -1;
        }
        for (int i = 0; i < WeaponSlotCount; i++)
        {
            if (final[i].IsEmpty || ownIndex[i] >= 0) continue;
            for (int j = 0; j < WeaponSlotCount; j++)
            {
                if (stillCarried[j] || !IsSame(final[i], start[j])) continue;
                stillCarried[j] = true;
                ownIndex[i] = j;
                break;
            }
        }
        return ownIndex;
    }

    private static bool Place(EquipmentElement[] result, EquipmentElement item, int preferredSlot)
    {
        if (TryPlace(result, item, preferredSlot)) return true;
        for (int i = 0; i < WeaponSlotCount; i++)
            if (TryPlace(result, item, i)) return true;
        return false;
    }

    private static bool TryPlace(EquipmentElement[] result, EquipmentElement item, int slot)
    {
        if (!result[slot].IsEmpty || !Equipment.IsItemFitsToSlot((EquipmentIndex)slot, item.Item)) return false;
        result[slot] = item;
        return true;
    }

    private static Equipment ResolveTarget(Equipment spawn, Hero hero)
    {
        Equipment battle = hero.BattleEquipment;
        Equipment civilian = hero.CivilianEquipment;
        Equipment stealth = hero.StealthEquipment;
        if (spawn == battle || spawn == civilian || spawn == stealth) return spawn;
        Equipment sameType = spawn.IsStealth ? stealth : spawn.IsCivilian ? civilian : battle;
        if (Matches(spawn, sameType)) return sameType;
        if (Matches(spawn, battle)) return battle;
        if (Matches(spawn, civilian)) return civilian;
        return Matches(spawn, stealth) ? stealth : null;
    }

    // Items only: other mods change the modifiers of worn gear during a battle (RBM armor wear).
    // Skips ExtraWeaponSlot (banners) and Horse/HorseHarness (stripped in sieges).
    private static bool Matches(Equipment spawn, Equipment set)
    {
        if (set == null) return false;
        for (int i = 0; i < (int)EquipmentIndex.ArmorItemEndSlot; i++)
        {
            if (i == (int)EquipmentIndex.ExtraWeaponSlot || spawn[i].Item == set[i].Item) continue;
            // Vanilla takes such weapons out of the spawn gear (Mission.DecideAgentSpawnEquipment).
            if (i < WeaponSlotCount && spawn[i].IsEmpty && set[i].Item.ItemFlags.HasAnyFlag(ItemFlags.CannotBePickedUp)) continue;
            return false;
        }
        return true;
    }
}
