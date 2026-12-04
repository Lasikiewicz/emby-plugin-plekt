using System;
using System.IO;
using System.Linq;
using Emby.Web.GenericEdit.Common;
using MediaBrowser.Common;
using MediaBrowser.Controller.Library;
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
    private readonly IApplicationHost _applicationHost;
    private string? _additionalWebhookUrls;
    private bool? _userEventFeedEnabled;

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationHost">Emby's application host.</param>
    public Plugin(IApplicationHost applicationHost)
        : base(applicationHost)
    {
        _applicationHost = applicationHost;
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

    /// <summary>Gets the additional webhook addresses.</summary>
    public string AdditionalWebhookUrls => _additionalWebhookUrls ??= GetOptions()?.BuildAdditionalWebhookUrls() ?? string.Empty;

    /// <summary>Gets whether users' own Plekt may read their events from the plugin. On unless the owner turned it off.</summary>
    public bool UserEventFeedEnabled => _userEventFeedEnabled ??= GetOptions()?.EnableUserEventFeed ?? true;

    /// <inheritdoc />
    public ImageFormat ThumbImageFormat => ImageFormat.Png;

    /// <inheritdoc />
    public Stream GetThumbImage() =>
        GetType().Assembly.GetManifestResourceStream(GetType().Namespace + ".thumb.png")!;

    /// <inheritdoc />
    protected override PluginOptions OnBeforeShowUI(PluginOptions options)
    {
        // Offer the server's users by name; the stored value is the dashless ID the payload uses.
        var users = _applicationHost.Resolve<IUserManager>().GetUserList(new())
            .OrderBy(user => user.Name, StringComparer.OrdinalIgnoreCase)
            .Select(user => new EditorSelectOption { Value = user.Id.ToString("N"), Name = user.Name, IsEnabled = true });
        options.UserOptions = new[] { new EditorSelectOption { Value = string.Empty, Name = "None", IsEnabled = true } }
            .Concat(users).ToList();
        return base.OnBeforeShowUI(options);
    }

    /// <inheritdoc />
    protected override bool OnOptionsSaving(PluginOptions options)
    {
        // The user list is rebuilt each time the page opens; do not store it.
        options.UserOptions = new();
        return base.OnOptionsSaving(options);
    }

    /// <inheritdoc />
    protected override void OnOptionsSaved(PluginOptions options)
    {
        base.OnOptionsSaved(options);
        _webhookUrl = options?.WebhookUrl?.Trim() ?? string.Empty;
        _additionalWebhookUrls = options?.BuildAdditionalWebhookUrls() ?? string.Empty;
        _userEventFeedEnabled = options?.EnableUserEventFeed ?? true;
    }
}
