using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using KeepWhatYouPickUp.Data;
using KeepWhatYouPickUp.Diagnostics;

namespace KeepWhatYouPickUp.Core;

// The only place mod code reads settings from. MCM loaded -> MCM. MCM not loaded -> ModConfiguration.xml.
internal static class ModSettings
{
    private static ModConfiguration _xml = new();
    private static XmlSerializer? _serializer;
    private static McmBridge? _mcm;

    internal static bool Enabled => _mcm != null ? _mcm.Enabled() : _xml.General.Enabled;

    internal static HeroScope Scope => _mcm != null ? _mcm.Scope() : _xml.General.Scope;

    internal static bool EnforceSkillRequirement => _mcm != null ? _mcm.EnforceSkillRequirement() : _xml.General.EnforceSkillRequirement;

    internal static bool HighlightUnusable => _mcm != null ? _mcm.HighlightUnusable() : _xml.General.HighlightUnusable;

    internal static bool BlockUnusablePickup => _mcm != null ? _mcm.BlockUnusablePickup() : _xml.General.BlockUnusablePickup;

    internal static bool LoseBrokenShields => _mcm != null ? _mcm.LoseBrokenShields() : _xml.General.LoseBrokenShields;

    // Throwing weapons only.
    internal static bool LoseSpentWeapons => _mcm != null ? _mcm.LoseSpentWeapons() : _xml.General.LoseSpentWeapons;

    internal static bool LoseSpentAmmo => _mcm != null ? _mcm.LoseSpentAmmo() : _xml.General.LoseSpentAmmo;

    internal static bool PersistSceneDrops => _mcm != null ? _mcm.PersistSceneDrops() : _xml.DroppedItems.PersistSceneDrops;

    // Percent per in-game day (0..100).
    internal static float StolenChance => _mcm != null ? _mcm.StolenChance() : _xml.DroppedItems.StolenChance;

    internal static bool LoggingEnabled => _mcm != null ? _mcm.LoggingEnabled() : _xml.TechnicalSettings.LoggingEnabled;

    private static XmlSerializer Serializer => _serializer ??= new XmlSerializer(typeof(ModConfiguration));

    // Called on every game start (campaign and custom battle): the pickup block also runs outside the campaign.
    internal static void Reload()
    {
        _mcm = null;
        _xml = new ModConfiguration();

        if (McmBridge.Current is { } mcm)
        {
            if (mcm.HasSettings())
            {
                _mcm = mcm;
                return;
            }

            KwypuLog.Warn("MCM is loaded but returned no settings for this mod. Using " + ModInfo.ConfigurationFileName + " instead.");
        }

        _xml = LoadFromFile();
        _xml.Clamp();
    }

    private static ModConfiguration LoadFromFile()
    {
        string path = Path.Combine(ModInfo.ModuleRoot, ModInfo.ConfigurationFileName);
        ModConfiguration configuration = new();

        if (!File.Exists(path))
        {
            KwypuLog.Warn(ModInfo.ConfigurationFileName + " was missing. Created it with the default settings.");
            TryWrite(path, configuration);
            return configuration;
        }

        try
        {
            configuration = Read(path);
            if (!HasEverySetting(path, configuration))
            {
                KwypuLog.Warn(ModInfo.ConfigurationFileName + " had missing settings. Added them with their default values.");
                TryWrite(path, configuration);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or XmlException)
        {
            KwypuLog.Warn(ModInfo.ConfigurationFileName + " was broken and was replaced with the default settings. Reason: " + (ex.InnerException?.Message ?? ex.Message));
            configuration = new ModConfiguration();
            TryWrite(path, configuration);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            KwypuLog.Warn(ModInfo.ConfigurationFileName + " could not be opened. Using the default settings. Reason: " + ex.Message);
            configuration = new ModConfiguration();
        }

        return configuration;
    }

    private static ModConfiguration Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Serializer.Deserialize(stream) as ModConfiguration ?? new ModConfiguration();
    }

    private static void TryWrite(string path, ModConfiguration configuration)
    {
        try
        {
            XmlWriterSettings writerSettings = new() { Indent = true, Encoding = Encoding.UTF8 };
            using XmlWriter writer = XmlWriter.Create(path, writerSettings);
            Serializer.Serialize(writer, configuration, NoNamespaces());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            KwypuLog.Warn(ModInfo.ConfigurationFileName + " could not be written. The settings are kept in memory for this session. Reason: " + ex.Message);
        }
    }

    private static bool HasEverySetting(string path, ModConfiguration configuration)
    {
        XDocument complete = new();
        using (XmlWriter writer = complete.CreateWriter())
        {
            Serializer.Serialize(writer, configuration, NoNamespaces());
        }

        XElement? fileRoot = XDocument.Load(path).Root;
        return fileRoot != null && complete.Root != null && ContainsEveryElement(fileRoot, complete.Root);
    }

    private static bool ContainsEveryElement(XElement actual, XElement expected)
    {
        foreach (XElement expectedChild in expected.Elements())
        {
            XElement? actualChild = actual.Element(expectedChild.Name);
            if (actualChild == null || !ContainsEveryElement(actualChild, expectedChild)) return false;
        }

        return true;
    }

    private static XmlSerializerNamespaces NoNamespaces()
    {
        XmlSerializerNamespaces namespaces = new();
        namespaces.Add(string.Empty, string.Empty);
        return namespaces;
    }
}
