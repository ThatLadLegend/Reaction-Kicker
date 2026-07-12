using Disqord;

namespace ZodiacBot.Commands;

/// <summary>Static helpers shared across all command modules.</summary>
internal static class CommandHelper
{
    // ── Permission denied response ─────────────────────────────────────────

    internal static LocalInteractionMessageResponse PermissionDenied(
        string command, string requiredLevel, List<ulong>? roles)
    {
        var roleList = roles != null && roles.Any()
            ? string.Join(", ", roles.Select(id => $"<@&{id}>"))
            : "*No roles assigned to this level.*";

        var embed = new LocalEmbed()
            .WithTitle("🚫 Access Denied")
            .WithDescription($"You don't have permission to use `/{command}`.")
            .WithColor(Color.Red)
            .AddField("Required Permission Level", $"`{requiredLevel}`", true)
            .AddField("Eligible Roles (or higher)", roleList)
            .WithFooter("Discord Administrators bypass these checks.");

        return EphemeralEmbed(embed);
    }

    // ── Response factories ─────────────────────────────────────────────────

    internal static LocalInteractionMessageResponse Ephemeral(string content) =>
        new LocalInteractionMessageResponse()
            .WithContent(content)
            .WithIsEphemeral();

    internal static LocalInteractionMessageResponse EphemeralEmbed(LocalEmbed embed) =>
        new LocalInteractionMessageResponse()
            .AddEmbed(embed)
            .WithIsEphemeral();
}
