using System.Collections.Generic;
using System.ComponentModel;
using Emby.Web.GenericEdit;
using Emby.Web.GenericEdit.Common;
using Emby.Web.GenericEdit.Validation;
using MediaBrowser.Model.Attributes;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Plekt connection settings, shown on Emby's generated plugin settings page.
/// </summary>
public sealed class PluginOptions : EditableOptionsBase
{
    /// <summary>The number of additional user rows shown on the settings page.</summary>
    public const int AdditionalUserSlots = 5;

    private const string UserDescription = "The Emby user whose events go to this address. Connect this Emby user in that person's Plekt account.";
    private const string AddressDescription = "The complete webhook address from that person's Plekt account, including its token.";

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
    [Description("Optional. Paste the complete address from Plekt > Settings > Media Servers > Webhooks, including its token. "
        + "Emby must be able to reach the host in the address. You can leave it empty; people's own Plekt can still read their events (see the next setting).")]
    public string WebhookUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether each Emby user's own Plekt may read that user's events from the plugin.
    /// </summary>
    [DisplayName("Let users' own Plekt read their playback events")]
    [Description("People you share this server with can connect their own Plekt with their own Emby sign-in "
        + "and get their playback and watched changes quickly, with no webhook address to set up. "
        + "Each person can read only their own events. Turn this off to stop it.")]
    public bool EnableUserEventFeed { get; set; } = true;

    /// <summary>Gets or sets the Emby users offered in the additional user selectors.</summary>
    [Browsable(false)]
    public List<EditorSelectOption> UserOptions { get; set; } = new();

    /// <summary>Gets or sets the Emby user for additional address 1.</summary>
    [DisplayName("Additional user 1")]
    [Description(UserDescription)]
    [SelectItemsSource(nameof(UserOptions))]
    public string AdditionalUser1 { get; set; } = string.Empty;

    /// <summary>Gets or sets additional address 1.</summary>
    [DisplayName("Additional user 1 webhook address")]
    [Description(AddressDescription)]
    public string AdditionalWebhookUrl1 { get; set; } = string.Empty;

    /// <summary>Gets or sets the Emby user for additional address 2.</summary>
    [DisplayName("Additional user 2")]
    [Description(UserDescription)]
    [SelectItemsSource(nameof(UserOptions))]
    public string AdditionalUser2 { get; set; } = string.Empty;

    /// <summary>Gets or sets additional address 2.</summary>
    [DisplayName("Additional user 2 webhook address")]
    [Description(AddressDescription)]
    public string AdditionalWebhookUrl2 { get; set; } = string.Empty;

    /// <summary>Gets or sets the Emby user for additional address 3.</summary>
    [DisplayName("Additional user 3")]
    [Description(UserDescription)]
    [SelectItemsSource(nameof(UserOptions))]
    public string AdditionalUser3 { get; set; } = string.Empty;

    /// <summary>Gets or sets additional address 3.</summary>
    [DisplayName("Additional user 3 webhook address")]
    [Description(AddressDescription)]
    public string AdditionalWebhookUrl3 { get; set; } = string.Empty;

    /// <summary>Gets or sets the Emby user for additional address 4.</summary>
    [DisplayName("Additional user 4")]
    [Description(UserDescription)]
    [SelectItemsSource(nameof(UserOptions))]
    public string AdditionalUser4 { get; set; } = string.Empty;

    /// <summary>Gets or sets additional address 4.</summary>
    [DisplayName("Additional user 4 webhook address")]
    [Description(AddressDescription)]
    public string AdditionalWebhookUrl4 { get; set; } = string.Empty;

    /// <summary>Gets or sets the Emby user for additional address 5.</summary>
    [DisplayName("Additional user 5")]
    [Description(UserDescription)]
    [SelectItemsSource(nameof(UserOptions))]
    public string AdditionalUser5 { get; set; } = string.Empty;

    /// <summary>Gets or sets additional address 5.</summary>
    [DisplayName("Additional user 5 webhook address")]
    [Description(AddressDescription)]
    public string AdditionalWebhookUrl5 { get; set; } = string.Empty;

    /// <summary>
    /// Returns the configured user and address pairs, including incomplete rows.
    /// </summary>
    /// <returns>One pair per row, in display order.</returns>
    public IReadOnlyList<(string UserId, string Url)> GetAdditionalPairs() => new[]
    {
        (AdditionalUser1, AdditionalWebhookUrl1),
        (AdditionalUser2, AdditionalWebhookUrl2),
        (AdditionalUser3, AdditionalWebhookUrl3),
        (AdditionalUser4, AdditionalWebhookUrl4),
        (AdditionalUser5, AdditionalWebhookUrl5),
    };

    /// <summary>
    /// Returns a problem with an additional row, or null when every row is complete or empty.
    /// </summary>
    /// <param name="row">The one-based row number.</param>
    /// <param name="userId">The selected Emby user ID.</param>
    /// <param name="url">The entered webhook address.</param>
    /// <returns>A message for the person editing settings, or null.</returns>
    public static string? ValidateAdditionalRow(int row, string? userId, string? url)
    {
        var hasUser = !string.IsNullOrWhiteSpace(userId);
        var address = url?.Trim() ?? string.Empty;
        if (!hasUser && address.Length == 0)
        {
            return null;
        }

        if (!hasUser)
        {
            return $"Choose the Emby user for additional user {row}, or clear its webhook address.";
        }

        if (address.Length == 0)
        {
            return $"Enter the Plekt webhook address for additional user {row}, or clear its user.";
        }

        return System.Uri.TryCreate(address, System.UriKind.Absolute, out var uri)
            && (uri.Scheme == System.Uri.UriSchemeHttp || uri.Scheme == System.Uri.UriSchemeHttps)
            && address.IndexOf(';') < 0
            ? null
            : $"The webhook address for additional user {row} must be a complete http or https address copied from Plekt.";
    }

    /// <summary>
    /// Returns every problem that stops the settings from saving. An empty webhook address is
    /// allowed: users' own Plekt can still read their events from the plugin.
    /// </summary>
    /// <returns>Field name and message pairs; empty when the settings can be saved.</returns>
    public IReadOnlyList<(string Field, string Message)> GetValidationErrors()
    {
        var errors = new List<(string Field, string Message)>();
        var pairs = GetAdditionalPairs();
        for (var i = 0; i < pairs.Count; i++)
        {
            var message = ValidateAdditionalRow(i + 1, pairs[i].UserId, pairs[i].Url);
            if (message is not null) errors.Add(("AdditionalWebhookUrl" + (i + 1), message));
        }

        return errors;
    }

    /// <inheritdoc />
    protected override void Validate(ValidationContext context)
    {
        base.Validate(context);
        foreach (var (field, message) in GetValidationErrors())
        {
            context.AddValidationError(field, message);
        }
    }

    /// <summary>
    /// Builds the semicolon-separated <c>userId|address</c> list the sender routes with.
    /// Rows missing a user or an address are skipped.
    /// </summary>
    /// <returns>The routing list, or an empty string.</returns>
    public string BuildAdditionalWebhookUrls()
    {
        var entries = new List<string>();
        foreach (var (userId, url) in GetAdditionalPairs())
        {
            var id = userId?.Trim() ?? string.Empty;
            var address = url?.Trim() ?? string.Empty;
            if (id.Length > 0 && address.Length > 0)
            {
                entries.Add(id + "|" + address);
            }
        }

        return string.Join(";", entries);
    }
}
