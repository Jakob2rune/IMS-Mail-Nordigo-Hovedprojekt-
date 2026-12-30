using IMSv3.Web.Languages;
using IMSv3.Web.Models.Constants;
using IMSv3.Web.Models.ViewModels;
using IMSv3.Web.Models.ViewModels.Communication;
using IMSv3.Web.Services.Interfaces;
using IMSv3.Web.Utilities;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Authorization;

namespace IMSv3.Web.Components.Communication.FieldComponents
{
    public partial class MailRecipientFieldsComponent : ComponentBase, IDisposable
    {
        private const int SEARCH_DELAY_MILLISECONDS = 200;
        private const int FOCUS_DELAY_MILLISECONDS = 150;
        private static readonly string[] Fields = [MailConstants.TO, MailConstants.CC, MailConstants.BCC];
        private readonly string _inputPrefix = Guid.NewGuid().ToString("N");
        private readonly List<string> _allowedTypes = [];
        private readonly Dictionary<string, PaginationModel<MailRecipientModel>> _results = [];
        private readonly Dictionary<string, int> _pageSizes = [];
        private readonly Dictionary<string, int> _loadVersions = [];
        private readonly Dictionary<string, string> _searches = [];
        private readonly HashSet<string> _errors = [];
        private readonly HashSet<string> _loadingTypes = [];
        private int _permissionVersion;
        private CancellationTokenSource _searchCancellation = new();
        private string? _activeField;
        private bool _loading;
        private int _focusVersion;
        private int _highlightedIndex = -1;
        private bool _disposed;

        [Parameter, EditorRequired] public EmailDraft Draft { get; set; } = default!;
        [Parameter] public bool IsReadOnly { get; set; }
        [Parameter] public EventCallback Changed { get; set; }
        [Inject] private ICommunicationService CommunicationService { get; set; } = default!;
        [Inject] private IUiFeatureAccessService FeatureAccess { get; set; } = default!;
        [Inject] private AuthenticationStateProvider Authentication { get; set; } = default!;

        protected override async Task OnInitializedAsync()
        {
            Authentication.AuthenticationStateChanged += AuthenticationChanged;
            await LoadPermissionsAsync();
        }

        private void AuthenticationChanged(Task<AuthenticationState> state)
        {
            if (_disposed)
                return;
            _permissionVersion++;
            CloseDropdown();
            _results.Clear();
            _errors.Clear();
            _allowedTypes.Clear();
            _searches.Clear();
            _ = InvokeAsync(async () =>
            {
                await state;
                await LoadPermissionsAsync();
                if (!_disposed)
                    StateHasChanged();
            });
        }

        private async Task LoadPermissionsAsync()
        {
            int version = ++_permissionVersion;
            bool customersAllowed = await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_CUSTOMER_RECIPIENTS);
            bool agentsAllowed = await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_AGENT_RECIPIENTS);
            if (_disposed || version != _permissionVersion)
                return;
            _allowedTypes.Clear();
            if (customersAllowed)
                _allowedTypes.Add(MailConstants.CUSTOMER);
            if (agentsAllowed)
                _allowedTypes.Add(MailConstants.AGENT);
        }

        private string InputId(string field) => _inputPrefix + field;
        private string DropdownId(string field) => InputId(field) + "-suggestions";
        private string GroupId(string field, string type) => DropdownId(field) + "-" + type;
        private string OptionId(MailRecipientModel recipient) => _inputPrefix + recipient.RecipientType + recipient.RecipientId;
        private List<MailRecipientModel> Options => _allowedTypes
            .Where(type => !_loadingTypes.Contains(type) && !_errors.Contains(type))
            .SelectMany(Suggestions)
            .ToList();
        private string? ActiveOptionId => _highlightedIndex >= 0 && _highlightedIndex < Options.Count
            ? OptionId(Options[_highlightedIndex])
            : null;
        private IEnumerable<MailRecipientModel> Suggestions(string type) => _results.TryGetValue(type, out PaginationModel<MailRecipientModel>? page)
            ? page.Items.Where(IsAvailable)
            : [];
        private bool IsHighlighted(MailRecipientModel recipient) => OptionId(recipient) == ActiveOptionId;
        private string OptionClass(MailRecipientModel recipient) => IsHighlighted(recipient)
            ? "mail-recipient__option--active"
            : string.Empty;
        private string SearchValue(string field) => _searches.GetValueOrDefault(field, string.Empty);
        private static string FieldLabel(string field) => field switch
        {
            MailConstants.TO => Translations.EmailComposer_To,
            MailConstants.CC => Translations.EmailComposer_Cc,
            _ => Translations.EmailComposer_Bcc
        };
        private static string TypeLabel(string type) => type switch
        {
            MailConstants.CUSTOMER => Translations.Common_Customers,
            _ => Translations.ImsMail_Agents
        };
        private List<MailRecipientModel> Recipients(string field) => field switch
        {
            MailConstants.TO => Draft.ToRecipients,
            MailConstants.CC => Draft.CcRecipients,
            _ => Draft.BccRecipients
        };
        private bool IsAvailable(MailRecipientModel recipient) => !Draft.ToRecipients
            .Concat(Draft.CcRecipients)
            .Concat(Draft.BccRecipients)
            .Any(selected => selected.RecipientType == recipient.RecipientType && selected.RecipientId == recipient.RecipientId);

        private async Task SearchAsync(string field, string search)
        {
            if (_disposed || IsReadOnly)
                return;
            _searchCancellation.Cancel();
            _searchCancellation.Dispose();
            _searchCancellation = new CancellationTokenSource();
            CancellationToken cancellationToken = _searchCancellation.Token;
            _activeField = field;
            _searches[field] = search;
            _loading = true;
            _results.Clear();
            _errors.Clear();
            _loadingTypes.Clear();
            _highlightedIndex = -1;
            try
            {
                await Task.Delay(SEARCH_DELAY_MILLISECONDS, cancellationToken);
                foreach (string type in _allowedTypes.ToArray())
                    await LoadPageAsync(type, 1, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                    _loading = false;
            }
        }

        private async Task LoadPageAsync(string type, int page, CancellationToken cancellationToken = default)
        {
            if (_disposed)
                return;
            if (cancellationToken == default)
                cancellationToken = _searchCancellation.Token;
            string? field = _activeField;
            if (field is null || _disposed || IsReadOnly || cancellationToken.IsCancellationRequested || !_allowedTypes.Contains(type))
                return;

            string search = SearchValue(field);
            int version = _loadVersions.GetValueOrDefault(type) + 1;
            _loadVersions[type] = version;
            _loadingTypes.Add(type);
            _highlightedIndex = -1;
            try
            {
                MailRecipientFilterModel filters = new()
                {
                    RecipientType = type,
                    Search = search,
                    Page = page,
                    PageSize = _pageSizes.GetValueOrDefault(type, 10)
                };
                ServiceResult<PaginationModel<MailRecipientModel>> result = await CommunicationService.FindMailRecipientsAsync(filters, cancellationToken);
                if (!IsCurrentRequest(type, field, search, version, cancellationToken))
                    return;
                if (result.HasError)
                    _errors.Add(type);
                else
                {
                    _errors.Remove(type);
                    _results[type] = result.Value;
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or System.Text.Json.JsonException)
            {
                if (IsCurrentRequest(type, field, search, version, cancellationToken))
                    _errors.Add(type);
            }
            finally
            {
                if (IsCurrentRequest(type, field, search, version, cancellationToken))
                    _loadingTypes.Remove(type);
            }
        }

        private bool IsCurrentRequest(string type, string field, string search, int version, CancellationToken cancellationToken)
        {
            return !_disposed
                && !cancellationToken.IsCancellationRequested
                && field == _activeField
                && search == SearchValue(field)
                && _loadVersions.GetValueOrDefault(type) == version;
        }

        private void KeepDropdownOpen() => _focusVersion++;

        private async Task CloseDropdownAfterFocusAsync()
        {
            int version = ++_focusVersion;
            await Task.Delay(FOCUS_DELAY_MILLISECONDS);
            if (!_disposed && version == _focusVersion)
                CloseDropdown();
        }

        private void CloseDropdown()
        {
            _searchCancellation.Cancel();
            _activeField = null;
            _loadingTypes.Clear();
            _highlightedIndex = -1;
            _loading = false;
        }

        private async Task HandleKeyAsync(string field, KeyboardEventArgs args)
        {
            if (args.Key == "Escape")
            {
                CloseDropdown();
                return;
            }
            if (_activeField != field || _loading || IsReadOnly)
                return;
            List<MailRecipientModel> options = Options;
            if (args.Key == "ArrowDown")
                _highlightedIndex = Math.Min(_highlightedIndex + 1, options.Count - 1);
            else if (args.Key == "ArrowUp" && options.Count > 0)
                _highlightedIndex = Math.Max(_highlightedIndex - 1, 0);
            else if (args.Key == "Enter" && _highlightedIndex >= 0 && _highlightedIndex < options.Count)
                await AddAsync(field, options[_highlightedIndex]);
        }

        private Task ChangePageSizeAsync(string type, int pageSize)
        {
            _pageSizes[type] = pageSize;
            return LoadPageAsync(type, 1);
        }

        private async Task AddAsync(string field, MailRecipientModel recipient)
        {
            if (_disposed || IsReadOnly || IsLockedReplyField(field))
                return;
            CancellationToken selectionToken = _searchCancellation.Token;
            string feature = recipient.RecipientType == MailConstants.CUSTOMER
                ? UiFeatureIds.IMS_MAIL_CUSTOMER_RECIPIENTS
                : UiFeatureIds.IMS_MAIL_AGENT_RECIPIENTS;
            if (!await FeatureAccess.IsAvailableAsync(feature))
                return;
            if (_disposed || selectionToken.IsCancellationRequested || IsReadOnly || _loading || _loadingTypes.Contains(recipient.RecipientType)
                || _activeField != field || IsLockedReplyField(field) || !_allowedTypes.Contains(recipient.RecipientType) || !IsAvailable(recipient))
                return;
            Recipients(field).Add(recipient);
            _searches[field] = string.Empty;
            CloseDropdown();
            await Changed.InvokeAsync();
        }

        private bool IsLockedReplyField(string field) => Draft.IsReply && field == MailConstants.TO;

        private async Task RemoveAsync(string field, MailRecipientModel recipient)
        {
            if (IsReadOnly || IsLockedReplyField(field))
                return;
            Recipients(field).Remove(recipient);
            await Changed.InvokeAsync();
        }

        private async Task OmitRecipientAsync(string address)
        {
            if (IsReadOnly)
                return;
            Draft.UnresolvedRecipients.Remove(address);
            await Changed.InvokeAsync();
        }

        public void Dispose()
        {
            _disposed = true;
            _permissionVersion++;
            Authentication.AuthenticationStateChanged -= AuthenticationChanged;
            _focusVersion++;
            _searchCancellation.Cancel();
            _searchCancellation.Dispose();
        }
    }
}
