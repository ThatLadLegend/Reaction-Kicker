namespace ZodiacBot.Models;

/// <summary>Root persisted data model.</summary>
public class BotData
{
    public PermissionConfig Perms { get; set; } = new();

    /// <summary>Log channel routing — keyed by event type string.</summary>
    public Dictionary<string, ulong> LogChannels { get; set; } = new();

    /// <summary>Per-guild verification configuration.</summary>
    public Dictionary<ulong, GuildVerificationConfig> GuildConfigs { get; set; } = new();

    /// <summary>
    /// Tracks which members have already verified.
    /// Key: guildId, Value: set of verified member IDs.
    /// Stored as List for JSON-serialisability.
    /// </summary>
    public Dictionary<ulong, List<ulong>> VerifiedMembers { get; set; } = new();
}
