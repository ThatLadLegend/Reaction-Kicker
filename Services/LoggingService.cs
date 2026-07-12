using Disqord;
using Disqord.Bot;
using Disqord.Bot.Commands;
using Disqord.Rest;
using Microsoft.Extensions.Logging;

namespace ZodiacBot.Services;

/// <summary>Routes log events to configured Discord channels.</summary>
public class LoggingService
{
    public static readonly string[] AvailableEventTypes =
    [
        // Permission / admin events
        "admin.levels.updated",
        "admin.perms.updated",
        "admin.logs.updated",
        "admin.config.updated",
        "admin.perms.failed",

        // Verification lifecycle events
        "verification.member.joined",
        "verification.member.verified",
        "verification.member.timeout",
        "verification.member.kicked",
        "verification.member.role-assigned",
        "verification.member.bypassed",
        "verification.member.cancelled",
        "verification.config.updated",
        "verification.config.enabled",
        "verification.config.disabled",
        "verification.stats.executed",

        // Error + general
        "command.executed",
        "command.autocomplete",
        "error",
        "all"
    ];

    private readonly DataService _data;
    private readonly ILogger<LoggingService> _logger;

    public LoggingService(DataService data, ILogger<LoggingService> logger)
    {
        _data   = data;
        _logger = logger;
    }

    /// <summary>
    /// Routes an embed to all channels configured for the given event type,
    /// and also to the "all" catch-all channel if configured.
    /// </summary>
    public async Task LogAsync(DiscordBotBase bot, string eventType, LocalEmbed embed)
    {
        var channels = _data.GetLogChannels();
        var targets  = new HashSet<ulong>();

        if (channels.TryGetValue(eventType, out var specific))
            targets.Add(specific);

        if (channels.TryGetValue("all", out var all))
            targets.Add(all);

        foreach (var channelId in targets)
        {
            try
            {
                await bot.SendMessageAsync(channelId, new LocalMessage().AddEmbed(embed));
                _logger.LogInformation(
                    "Sent log embed to channel {ChannelId} for event '{EventType}'.", channelId, eventType);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to send log embed to channel {ChannelId} for event '{EventType}'", channelId, eventType);
            }
        }
    }

    /// <summary>
    /// Logs slash command executions to the dedicated "command.executed" channel only — intentionally skips the "all" bucket.
    /// </summary>
    public async Task LogCommandExecutionAsync(IDiscordCommandContext context)
    {
        if (context.Command == null) return;

        var embed = BuildEmbed("Command Executed",
                $"**{context.Author.Mention}** executed `{context.Command.Name}` with arguments: {context.Command.Parameters}.", Color.LightPink)
            .AddField("User ID",  context.Author.Id.ToString(), true)
            .AddField("Channel",  $"<#{context.ChannelId}>",    true);

        if (context is Disqord.Bot.Commands.Application.IDiscordApplicationCommandContext appCtx
            && appCtx.Arguments != null)
        {
            var args = new List<string>();
            foreach (var kvp in appCtx.Arguments)
            {
                var valStr = kvp.Value?.ToString() ?? "null";
                if      (kvp.Value is IMember  m) valStr = $"{m.Tag} ({m.Id})";
                else if (kvp.Value is IChannel c) valStr = $"#{c.Name} ({c.Id})";
                else if (kvp.Value is IRole    r) valStr = $"{r.Name} ({r.Id})";
                args.Add($"**{kvp.Key.Name}**: {valStr}");
            }

            if (args.Count > 0)
            {
                var chunk = string.Join("\n", args);
                if (chunk.Length > 1024) chunk = chunk[..1020] + "...";
                embed.AddField("Arguments", chunk, false);
            }
        }

        var channels = _data.GetLogChannels();
        if (!channels.TryGetValue("command.executed", out var channelId)) return;

        try
        {
            await context.Bot.SendMessageAsync(channelId, new LocalMessage().AddEmbed(embed));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to send command.executed log to channel {ChannelId}", channelId);
        }
    }

    /// <summary>Shared embed factory.</summary>
    public static LocalEmbed BuildEmbed(string title, string description, Color? color = null)
    {
        var embed = new LocalEmbed()
            .WithTitle(title)
            .WithDescription(description)
            .WithTimestamp(DateTimeOffset.UtcNow);

        if (color.HasValue)
            embed.WithColor(color.Value);

        return embed;
    }
}
