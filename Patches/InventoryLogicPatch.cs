using HarmonyLib;
using Helpers;
using KeepWhatYouPickUp.Missions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace KeepWhatYouPickUp.Patches;

// KWYPU-FEATURE: pickups and drops are saved before an inventory or trade screen opens during a mission | gate: setting:Enabled + setting:Scope | Prefix: must run before the screen reads the hero's gear and the party inventory (never skips)
[HarmonyPatch(typeof(InventoryLogic), nameof(InventoryLogic.Initialize),
    typeof(ItemRoster), typeof(ItemRoster), typeof(TroopRoster), typeof(bool), typeof(bool), typeof(CharacterObject),
    typeof(InventoryScreenHelper.InventoryCategoryType), typeof(IMarketData), typeof(bool),
    typeof(InventoryScreenHelper.InventoryMode), typeof(TextObject), typeof(TroopRoster), typeof(InventoryLogic.CapacityData))]
internal class InventoryLogicPatch
{
    private static void Prefix() => KeepPickupsMissionBehavior.Current?.SavePartyNow();
}
