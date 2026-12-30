namespace Nordigo.Gateway.Configurations;

/// <summary>
/// Settings used to validate and queue Microsoft Graph mail notifications for an active company.
/// </summary>
public class GraphMailNotificationSettings
{
    /// <summary>
    /// Microsoft Entra tenant ID configured in FirmaConfig for the shared mailbox.
    /// </summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>
    /// Microsoft Graph subscription ID configured in FirmaConfig.
    /// </summary>
    public string SubscriptionId { get; set; } = string.Empty;

    /// <summary>
    /// Microsoft Entra object ID of the shared mailbox configured in FirmaConfig.
    /// </summary>
    public string MailboxId { get; set; } = string.Empty;

    /// <summary>
    /// Company database name resolved from the active company registry in Faelles.
    /// </summary>
    public string Company { get; set; } = string.Empty;

    /// <summary>
    /// Shared secret configured in FirmaConfig and compared with the notification's clientState.
    /// </summary>
    public string ClientState { get; set; } = string.Empty;
}
