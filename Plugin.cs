using System;
using System.IO;
using MediaBrowser.Common;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Drawing;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Sends Emby playback and watch-state events to Plekt.
/// </summary>
public sealed class Plugin : BasePluginSimpleUI<PluginOptions>, IHasThumbImage
{
    /// <summary>
    /// A stable identifier for this plugin.
    /// </summary>
    public static readonly Guid PluginId = Guid.Parse("b4cf9a7c-ddb5-46b0-8223-ab2048d33e0b");

    private string? _webhookUrl;

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationHost">Emby's application host.</param>
    public Plugin(IApplicationHost applicationHost)
        : base(applicationHost)
    {
        Instance = this;
    }

    /// <inheritdoc />
    public override string Name => "Plekt";

    /// <inheritdoc />
    public override string Description => "Send Emby playback and watch-state changes to Plekt.";

    /// <inheritdoc />
    public override Guid Id => PluginId;

    /// <summary>
    /// Gets the loaded plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <summary>
    /// Gets the configured Plekt webhook address, or an empty string.
    /// </summary>
    public string WebhookUrl => _webhookUrl ??= GetOptions()?.WebhookUrl?.Trim() ?? string.Empty;

    /// <inheritdoc />
    public ImageFormat ThumbImageFormat => ImageFormat.Png;

    /// <inheritdoc />
    public Stream GetThumbImage() =>
        GetType().Assembly.GetManifestResourceStream(GetType().Namespace + ".thumb.png")!;

    /// <inheritdoc />
    protected override void OnOptionsSaved(PluginOptions options)
    {
        base.OnOptionsSaved(options);
        _webhookUrl = options?.WebhookUrl?.Trim() ?? string.Empty;
    }
}
