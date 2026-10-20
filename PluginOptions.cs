using System.ComponentModel;
using Emby.Web.GenericEdit;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Plekt connection settings, shown on Emby's generated plugin settings page.
/// </summary>
public sealed class PluginOptions : EditableOptionsBase
{
    /// <inheritdoc />
    public override string EditorTitle => "Plekt";

    /// <inheritdoc />
    public override string EditorDescription =>
        "Sends playback and explicit watched or unwatched changes to Plekt. "
        + "While this plugin is set up, turn off any Emby webhook that posts to the same Plekt server, "
        + "or every event arrives twice.";

    /// <summary>
    /// Gets or sets the complete webhook address copied from Plekt.
    /// </summary>
    [DisplayName("Plekt webhook address")]
    [Description("Paste the complete address from Plekt > Settings > Media Servers > Webhooks, including its token. "
        + "Emby must be able to reach the host in the address.")]
    public string WebhookUrl { get; set; } = string.Empty;
}
