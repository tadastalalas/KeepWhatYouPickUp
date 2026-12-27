using System.Collections.Generic;
using KeepWhatYouPickUp.Core;
using KeepWhatYouPickUp.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Missions;

namespace KeepWhatYouPickUp.Missions;

// KWYPU-FEATURE: picked-up weapons stay on the hero after the mission; unusable ones go to the party inventory | gate: setting:Enabled + setting:Scope
internal sealed class KeepPickupsMissionBehavior : MissionLogic, IMissionListener
{
    // Null value = the hero does not wear one of his own sets.
    private readonly Dictionary<Agent, HeroLoadout> _loadouts = [];
    private readonly Dictionary<Agent, EquipmentElement[]> _snapshots = [];
    private readonly Dictionary<Agent, List<EquipmentElement>> _drops = [];
    private readonly HashSet<Agent> _done = [];
    private bool _notKeptShown;

    internal static KeepPickupsMissionBehavior Current { get; private set; }

    // Not OnBehaviorInitialize: vanilla never calls it for behaviors added in SubModule.OnMissionBehaviorInitialize.
    public override void OnCreated()
    {
        base.OnCreated();
        Current = this;
        Mission.AddListener(this);
        Mission.OnItemDrop += OnItemDrop;
    }

    public override void OnRemoveBehavior()
    {
        Mission.RemoveListener(this);
        Mission.OnItemDrop -= OnItemDrop;
        Finish();
        base.OnRemoveBehavior();
    }

    // Fires for every spawn and every re-equip (stealth clothes, inventory closed in a town).
    void IMissionListener.OnEquipItemsFromSpawnEquipment(Agent agent, Agent.CreationType creationType)
    {
        if (!EquipmentPersistence.TryGetHero(agent, out Hero hero)) return;
        // Vanilla also calls this before the slots are refilled and when only the looks are refreshed.
        if (_loadouts.ContainsKey(agent) && !HoldsSpawnWeapons(agent)) return;
        _loadouts[agent] = EquipmentPersistence.Capture(agent, hero, useLive: true);
        _drops.Remove(agent);
        _snapshots.Remove(agent);
    }

    // Called from the Agent.Die prefix: exact slots right before native KO/death, so broken shields and spent javelins are seen.
    internal void RecordDeath(Agent agent)
    {
        if (EquipmentPersistence.IsEligible(agent, out _)) Snapshot(agent);
    }

    internal void RecordPickup(Agent agent, SpawnedItemEntity spawned)
    {
        if (!EquipmentPersistence.IsEligible(agent, out Hero hero)) return;
        EquipmentElement item = EquipmentPersistence.ToElement(spawned.WeaponCopy);
        if (_drops.TryGetValue(agent, out List<EquipmentElement> drops)) EquipmentPersistence.TakeMatch(drops, item);
        Snapshot(agent);
        if (agent.IsMainAgent && !item.IsEmpty) NotifyPickup(agent, hero, item);
    }

    // Before an inventory or trade screen opens: closing it re-equips every hero of the main party from his set, which
    // would undo pickups and hand back dropped weapons that still lie on the ground.
    internal void SavePartyNow()
    {
        if (Mission == null) return;
        AgentReadOnlyList agents = Mission.Agents;
        for (int i = 0; i < agents.Count; i++) SaveNow(agents[i]);
    }

    private void SaveNow(Agent agent)
    {
        if (agent == null || !agent.IsActive() || _done.Contains(agent)) return;
        if (!EquipmentPersistence.IsEligible(agent, out Hero hero)) return;
        if (!agent.IsMainAgent && hero.PartyBelongedTo != MobileParty.MainParty) return;
        HeroLoadout loadout = LoadoutOf(agent, hero);
        if (loadout == null || !Persist(agent, hero, loadout, null, false)) return;
        // The listener above then records the new starting weapons.
        agent.UpdateSpawnEquipmentAndRefreshVisuals(loadout.Target);
    }

    // False when leaving the item in the scene for later visits would double it: the hero gets this item back anyway.
    internal bool CanStayInScene(Agent agent, EquipmentElement item)
    {
        if (!EquipmentPersistence.TryGetHero(agent, out Hero hero)) return false;
        HeroLoadout loadout = LoadoutOf(agent, hero);
        if (loadout == null) return !IsSpawnWeapon(agent, item);
        int index = loadout.IndexOfStart(item);
        return index < 0 || !loadout.IsStoreOnly && !loadout.Own[index].IsQuestItem;
    }

    public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
    {
        if (affectedAgent == null) return;
        PersistOnce(affectedAgent, agentState == AgentState.Killed || agentState == AgentState.Unconscious);
        _loadouts.Remove(affectedAgent);
        _snapshots.Remove(affectedAgent);
        _drops.Remove(affectedAgent);
    }

    protected override void OnEndMission()
    {
        AgentReadOnlyList agents = Mission.Agents;
        for (int i = 0; i < agents.Count; i++) PersistOnce(agents[i], false);
        Finish();
    }

    // Fired only from Mission.SpawnWeaponAsDropFromAgentAux, after the slot is emptied. Drops while alive only:
    // weapons falling from a knocked-out or killed hero must not cost them their gear.
    private void OnItemDrop(Agent agent, SpawnedItemEntity spawned)
    {
        if (agent == null || spawned == null || agent.Health <= 0f) return;
        if (!EquipmentPersistence.IsEligible(agent, out _)) return;
        EquipmentElement item = EquipmentPersistence.ToElement(spawned.WeaponCopy);
        if (item.IsEmpty) return;
        if (!_drops.TryGetValue(agent, out List<EquipmentElement> drops))
        {
            drops = [];
            _drops[agent] = drops;
        }
        drops.Add(item);
        Snapshot(agent);
        if (ModSettings.LoggingEnabled) KwypuLog.Debug($"Drop hero={agent.Name} item={item.Item.StringId}");
    }

    private HeroLoadout LoadoutOf(Agent agent, Hero hero)
    {
        if (_loadouts.TryGetValue(agent, out HeroLoadout loadout)) return loadout;
        loadout = EquipmentPersistence.Capture(agent, hero, useLive: false);
        _loadouts[agent] = loadout;
        return loadout;
    }

    private static bool HoldsSpawnWeapons(Agent agent)
    {
        for (int i = 0; i < EquipmentPersistence.WeaponSlotCount; i++)
            if (!EquipmentPersistence.IsSame(EquipmentPersistence.ToElement(agent.Equipment[i]), agent.SpawnEquipment[i])) return false;
        return true;
    }

    private static bool IsSpawnWeapon(Agent agent, EquipmentElement item)
    {
        for (int i = 0; i < EquipmentPersistence.WeaponSlotCount; i++)
            if (EquipmentPersistence.IsSame(agent.SpawnEquipment[i], item)) return true;
        return false;
    }

    // Last known slots (pickup, drop, right before death); used for KO/killed agents whose slots native may clear on death.
    private void Snapshot(Agent agent)
    {
        if (!_snapshots.TryGetValue(agent, out EquipmentElement[] snap))
        {
            snap = new EquipmentElement[EquipmentPersistence.WeaponSlotCount];
            _snapshots[agent] = snap;
        }
        for (int i = 0; i < snap.Length; i++) snap[i] = EquipmentPersistence.Usable(agent.Equipment[i]);
    }

    private void NotifyPickup(Agent agent, Hero hero, EquipmentElement item)
    {
        HeroLoadout loadout = LoadoutOf(agent, hero);
        if (loadout == null)
        {
            if (_notKeptShown) return;
            _notKeptShown = true;
            Show(Texts.PickupNotKept);
            return;
        }
        if (loadout.IndexOfStart(item) >= 0) return;
        ItemObject it = item.Item;
        if (EquipmentPersistence.IsEnforced && !EquipmentPersistence.MeetsSkill(agent.Character, it))
            Show(Texts.PickupSkill(item.GetModifiedItemName(), it.RelevantSkill.Name, it.Difficulty, agent.Character.GetSkillValue(it.RelevantSkill)));
        else if (EquipmentPersistence.IsCivilianBlocked(loadout.Target, it))
            Show(Texts.PickupCivilian(item.GetModifiedItemName()));
        else if (EquipmentPersistence.IsStealthBlocked(loadout.Target, it))
            Show(Texts.PickupStealth(item.GetModifiedItemName()));
    }

    private void PersistOnce(Agent agent, bool useSnapshotForEmpty)
    {
        if (!EquipmentPersistence.IsEligible(agent, out Hero hero) || !_done.Add(agent)) return;
        HeroLoadout loadout = LoadoutOf(agent, hero);
        if (loadout == null) return;
        _snapshots.TryGetValue(agent, out EquipmentElement[] snap);
        Persist(agent, hero, loadout, snap, useSnapshotForEmpty);
    }

    private bool Persist(Agent agent, Hero hero, HeroLoadout loadout, EquipmentElement[] snap, bool useSnapshotForEmpty)
    {
        _drops.TryGetValue(agent, out List<EquipmentElement> drops);
        List<EquipmentElement> kept = [];
        List<EquipmentElement> stored = [];
        bool changed = EquipmentPersistence.Apply(loadout, agent, hero, snap, useSnapshotForEmpty, drops, kept, stored);
        EquipmentPersistence.Store(hero, stored);
        if (hero == Hero.MainHero)
        {
            if (kept.Count > 0) Show(Texts.SummaryKept(Names(kept)));
            if (stored.Count > 0) Show(Texts.SummaryStored(Names(stored)));
        }
        if (ModSettings.LoggingEnabled) KwypuLog.Debug($"Persist hero={hero.Name} state={agent.State} kept=[{Names(kept)}] stored=[{Names(stored)}] changed={changed}");
        return changed;
    }

    // _done stays: agents removed while the mission closes must not be saved a second time.
    private void Finish()
    {
        if (Current == this) Current = null;
        _loadouts.Clear();
        _snapshots.Clear();
        _drops.Clear();
    }

    private static string Names(List<EquipmentElement> items)
    {
        string[] names = new string[items.Count];
        for (int i = 0; i < items.Count; i++) names[i] = items[i].GetModifiedItemName().ToString();
        return string.Join(", ", names);
    }

    private static void Show(TextObject text) => InformationManager.DisplayMessage(new InformationMessage(text.ToString(), Colors.Yellow));

    #region Unused IMissionListener members
    void IMissionListener.OnEquipItemsFromSpawnEquipmentBegin(Agent agent, Agent.CreationType creationType) { }

    void IMissionListener.OnEndMission() { }

    void IMissionListener.OnMissionModeChange(MissionMode oldMissionMode, bool atStart) { }

    void IMissionListener.OnConversationCharacterChanged() { }

    void IMissionListener.OnResetMission() { }

    void IMissionListener.OnDeploymentPlanMade(Team team, bool isFirstPlan) { }
    #endregion
}
