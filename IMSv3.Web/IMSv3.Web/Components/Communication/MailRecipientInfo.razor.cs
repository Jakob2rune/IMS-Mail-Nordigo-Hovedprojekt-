using IMSv3.Web.Components.Common;
using IMSv3.Web.Languages;
using IMSv3.Web.Models.Constants;
using IMSv3.Web.Models.ViewModels;
using IMSv3.Web.Models.ViewModels.Communication;
using IMSv3.Web.Pages.Customer;
using IMSv3.Web.Services;
using IMSv3.Web.Services.Interfaces;
using IMSv3.Web.Utilities.Extensions;
using Microsoft.AspNetCore.Components;

namespace IMSv3.Web.Components.Communication
{
    public partial class MailRecipientInfo : NordigoBaseComponent
    {
        [Inject] private TabService TabService { get; set; } = default!;
        [Inject] private IUiFeatureAccessService FeatureAccess { get; set; } = default!;
        [Inject] private IMessageComposeCoordinator ComposeCoordinator { get; set; } = default!;
        [Parameter] public RenderFragment? RowContent { get; set; }
        [Parameter] public RenderFragment? ChildContent { get; set; }
        [Parameter] public string? FullName { get; set; }
        [Parameter] public string DisplayName { get; set; } = string.Empty;
        [Parameter] public string? Address { get; set; }
        [Parameter] public string? RecipientType { get; set; }
        [Parameter] public int? RecipientId { get; set; }

        private readonly string _cardId = $"recipient-{Guid.NewGuid():N}";
        private string RecipientName => string.IsNullOrWhiteSpace(FullName) || FullName.Contains("ims+", StringComparison.OrdinalIgnoreCase)
            ? DisplayName
            : FullName;
        private string? VisibleAddress => string.IsNullOrWhiteSpace(Address) || Address.Contains("ims+", StringComparison.OrdinalIgnoreCase)
            ? null
            : Address;

        private string EmailLabel => VisibleAddress ?? Translations.Common_Unknown;

        private string? SendFeature => RecipientType switch
        {
            MailConstants.CUSTOMER => UiFeatureIds.IMS_MAIL_CUSTOMER_RECIPIENTS,
            MailConstants.AGENT => UiFeatureIds.IMS_MAIL_AGENT_RECIPIENTS,
            _ => null
        };

        private string TypeLabel => RecipientType switch
        {
            MailConstants.CUSTOMER => Translations.Common_Customer,
            MailConstants.AGENT => Translations.ImsMail_Agent,
            _ => Translations.Common_Unknown
        };

        private async Task NewEmailAsync()
        {
            if (SendFeature is not string feature || RecipientId is not int id || id <= 0 || RecipientType is null)
                return;

            MailRecipientModel recipient = new()
            {
                RecipientType = RecipientType,
                RecipientId = id,
                DisplayName = RecipientName,
                Address = Address
            };
            if (await FeatureAccess.IsAvailableAsync(feature) && !IsDisposed)
                ComposeCoordinator.OpenRoutedEmail(recipient: recipient);
        }

        private async Task OpenCustomerAsync()
        {
            if (RecipientType != MailConstants.CUSTOMER || RecipientId is not int id || id <= 0 ||
                !await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_OPEN_CUSTOMER) || IsDisposed)
                return;

            TabItemModel tab = new TabItemModel
            {
                Name = $"Customer {id}",
                Title = DisplayName,
                Icon = "fa-solid fa-user",
                CanBeClosed = true,
                Content = builder =>
                {
                    builder.OpenComponent<CustomerManagement>(0);
                    builder.AddAttribute(1, nameof(CustomerManagement.CustomerId), id);
                    builder.CloseComponent();
                }
            }.WithPersistence(TabPersistenceTypes.CustomerManagement, (nameof(CustomerManagement.CustomerId), id));

            if (!TabService.TryOpenTab(tab))
                ShowTabLimitWarning();
        }
    }
}
