using KeepWhatYouPickUp.Core;
using KeepWhatYouPickUp.Data;

namespace KeepWhatYouPickUp.Mcm;

// Created by McmBridge.Load. Reads the live values, players change them in the middle of a game.
internal sealed class McmSettingsReader : McmBridge
{
    internal override bool HasSettings() => MCMSettings.Instance != null;

    internal override bool Enabled() => MCMSettings.Instance?.Enabled ?? ModConfiguration.EnabledDefault;

    internal override HeroScope Scope() => MCMSettings.Instance?.Scope is { } scope ? ToScope(scope.SelectedIndex) : ModConfiguration.ScopeDefault;

    internal override bool EnforceSkillRequirement() => MCMSettings.Instance?.EnforceSkillRequirement ?? ModConfiguration.EnforceSkillRequirementDefault;

    internal override bool HighlightUnusable() => MCMSettings.Instance?.HighlightUnusable ?? ModConfiguration.HighlightUnusableDefault;

    internal override bool BlockUnusablePickup() => MCMSettings.Instance?.BlockUnusablePickup ?? ModConfiguration.BlockUnusablePickupDefault;

    internal override bool LoseBrokenShields() => MCMSettings.Instance?.LoseBrokenShields ?? ModConfiguration.LoseBrokenShieldsDefault;

    internal override bool LoseSpentWeapons() => MCMSettings.Instance?.LoseSpentWeapons ?? ModConfiguration.LoseSpentWeaponsDefault;

    internal override bool LoseSpentAmmo() => MCMSettings.Instance?.LoseSpentAmmo ?? ModConfiguration.LoseSpentAmmoDefault;

    internal override bool PersistSceneDrops() => MCMSettings.Instance?.PersistSceneDrops ?? ModConfiguration.PersistSceneDropsDefault;

    internal override float StolenChance() => MCMSettings.Instance?.StolenChance ?? ModConfiguration.StolenChanceDefault;

    internal override bool LoggingEnabled() => MCMSettings.Instance?.LoggingEnabled ?? ModConfiguration.LoggingEnabledDefault;

    // Same mapping as the dropdown always had: 0 = player, 1 = player clan, anything else = all heroes.
    private static HeroScope ToScope(int index) => index switch
    {
        0 => HeroScope.PlayerOnly,
        1 => HeroScope.PlayerAndClan,
        _ => HeroScope.AllHeroes,
    };
}
