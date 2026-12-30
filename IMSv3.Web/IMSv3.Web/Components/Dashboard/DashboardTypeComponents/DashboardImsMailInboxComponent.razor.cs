using IMSv3.Web.Components.Common;
using IMSv3.Web.Models.Constants;
using IMSv3.Web.Models.ViewModels;
using IMSv3.Web.Models.ViewModels.Communication;
using IMSv3.Web.Pages.Communication;
using IMSv3.Web.Services;
using Microsoft.AspNetCore.Components;

namespace IMSv3.Web.Components.Dashboard.DashboardTypeComponents
{
    public partial class DashboardImsMailInboxComponent : NordigoBaseComponent
    {
        [Inject] private TabService TabService { get; set; } = default!;

        private ImsMail? _mail;
        private bool _wasVisible;

        protected override void OnInitialized()
        {
            _wasVisible = IsVisible();
            TabService.TabsChanged += OnWorkspaceTabsChanged;
        }

        private bool IsVisible() => TabService.IsPrimaryTab(WorkspaceTab) || TabService.IsPinnedTab(WorkspaceTab);

        private void OnWorkspaceTabsChanged()
        {
            bool visible = IsVisible();
            bool becameVisible = visible && !_wasVisible;
            _wasVisible = visible;
            if (becameVisible && !IsDisposed && _mail is not null)
                _ = _mail.RefreshInboxAsync();
        }

        private void OpenInbox(MailConversationSummaryModel? item)
        {
            if (IsDisposed)
                return;

            TabItemModel tab = TabService.Tabs.FirstOrDefault(tab => tab.Name == Constants.Tabs.IMS_MAIL) ?? ImsMail.CreateTab();
            tab.State = (object?)item ?? MailFolder.Inbox;
            if (!TabService.TryOpenTab(tab))
                ShowTabLimitWarning();
        }

        public override void Dispose()
        {
            TabService.TabsChanged -= OnWorkspaceTabsChanged;
            base.Dispose();
        }
    }
}
