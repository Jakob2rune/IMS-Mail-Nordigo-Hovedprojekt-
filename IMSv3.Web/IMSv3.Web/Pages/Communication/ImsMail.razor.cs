using Blazored.LocalStorage;
using IMSv3.Web.Components.Common;
using IMSv3.Web.Languages;
using IMSv3.Web.Models.Constants;
using IMSv3.Web.Models.ViewModels;
using IMSv3.Web.Models.ViewModels.Communication;
using IMSv3.Web.Services;
using IMSv3.Web.Services.Interfaces;
using IMSv3.Web.Utilities;
using IMSv3.Web.Utilities.Extensions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using System.Net;

namespace IMSv3.Web.Pages.Communication
{
    public partial class ImsMail : NordigoBaseComponent
    {
        private const string ROUTING_PREFIX = "ims+";
        private const int SEARCH_DELAY_MILLISECONDS = 200;
        private CancellationTokenSource _lifetime = new();
        private PaginationModel<MailConversationSummaryModel> _mailbox = EmptyMailbox();
        private MailFolder _folder = MailFolder.Inbox;
        private MailConversationSummaryModel? _activeItem;
        private MailConversationModel? _conversation;
        private readonly HashSet<long> _expandedMessages = [];
        private readonly HashSet<(Guid, long?)> _updatingReadStates = [];
        private MailMessageModel? _pendingReadMessage;
        private string _search = string.Empty;
        private string? _listError;
        private string? _detailError;
        [Parameter] public EventCallback<MailConversationSummaryModel?> InboxRequested { get; set; }

        private int? _inboxUnreadCount;
        private CancellationTokenSource? _unreadCountRequest;
        private bool _allowed;
        private bool _loading = true;
        private bool _threadLoading;
        private bool _scrollToReply;
        private bool _refreshingStatus;
        private MouseEventArgs? _menuPosition;
        private IReadOnlyList<RightClickMenuItem<Func<Task>>> _menuItems = [];
        private bool _moving;
        private bool _canMove;
        private bool _showEmailSettings;
        private Guid? _draggedConversationId;
        private MailFolder? _hoveredFolder;
        private bool CanDragConversation => _canMove && !_moving && HasConversationList;
        private int _loadVersion;
        private int _threadVersion;
        private int _searchVersion;
        private int _historyPage = 1;
        private int _historySize = 10;
        private string _userKey = string.Empty;

        [Inject] private IMessageComposeCoordinator ComposeCoordinator { get; set; } = default!;

        [Inject] private ICommunicationService CommunicationService { get; set; } = default!;
        [Inject] private IUiFeatureAccessService FeatureAccess { get; set; } = default!;
        [Inject] private AuthenticationStateProvider Authentication { get; set; } = default!;
        [Inject] private TabService TabService { get; set; } = default!;

        [Inject] private ILocalStorageService Storage { get; set; } = default!;
        private static readonly string[] Reactions = ["👍", "❤️", "🎉", "😂", "🪰"];
        private long? _reactionPicker;
        private readonly Dictionary<long, string> _reactions = [];

        private string ReactionKey(Guid conversationId, long messageId) => $"ims-mail.reaction:{_userKey}:{conversationId}:{messageId}";

        private async Task SetReactionAsync(long messageId, string reaction)
        {
            if (_conversation is null || !Reactions.Contains(reaction))
                return;
            int version = _threadVersion;
            string key = ReactionKey(_conversation.ConversationId, messageId);
            _reactionPicker = null;
            try
            {
                if (_reactions.GetValueOrDefault(messageId) == reaction)
                {
                    await Storage.RemoveItemAsync(key);
                    if (version == _threadVersion && !IsDisposed)
                        _reactions.Remove(messageId);
                    return;
                }
                await Storage.SetItemAsync(key, reaction);
                if (version == _threadVersion && !IsDisposed)
                    _reactions[messageId] = reaction;
            }
            catch (Microsoft.JSInterop.JSException)
            {
                if (!IsDisposed)
                    ShowErrorToast(Translations.ImsMail_Title, Translations.ImsMail_OperationFailed);
            }
        }

        private static readonly MailFolder[] MoveFolders = [MailFolder.Inbox, MailFolder.Archive, MailFolder.Junk, MailFolder.Deleted];

        private bool HasConversationList => _folder != MailFolder.Drafts;
        private bool CanRestoreFolder => _folder != MailFolder.Inbox && MoveFolders.Contains(_folder);
        private MessageComposeSession? EmbeddedSession => ComposeCoordinator.Sessions.FirstOrDefault(session => session.IsEmbedded);
        private string ReadingClass => _activeItem is null && EmbeddedSession is null
            ? string.Empty
            : "ims-mail--reading";
        private IEnumerable<MailMessageModel> Messages => _conversation?.Messages.Items.OrderBy(message => message.Timestamp).ThenBy(message => message.Id) ?? Enumerable.Empty<MailMessageModel>();
        private MailMessageModel? LatestMessage => Messages.LastOrDefault();
        private string ActiveClass(MailConversationSummaryModel item) => item.ConversationId == _activeItem?.ConversationId
            ? "ims-mail__row--active"
            : string.Empty;
        private string? ActiveAria(MailConversationSummaryModel item) => item.ConversationId == _activeItem?.ConversationId
            ? "true"
            : null;
        private string SubjectClass(MailConversationSummaryModel item) => item.HasUnreadMessages
            ? "ims-mail__subject ims-mail__subject--unread"
            : "ims-mail__subject";

        private static string DeliveryLabel(string? status) => status switch
        {
            MailConstants.PENDING => Translations.ImsMail_Pending,
            MailConstants.SCHEDULED => Translations.CommunicationMessages_Planned,
            MailConstants.SENT => Translations.ImsMail_Sent,
            MailConstants.FAILED => Translations.ImsMail_Failed,
            _ => string.Empty
        };

        private static string DisplaySubject(string subject) => string.IsNullOrWhiteSpace(subject)
            ? Translations.EmailComposer_NoSubject
            : subject;

        private static string VisibleNames(string? names)
        {
            string[] entries = (names ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return string.Join("; ", entries.Where(entry => !entry.StartsWith(ROUTING_PREFIX, StringComparison.OrdinalIgnoreCase)
                && !entry.Contains("<" + ROUTING_PREFIX, StringComparison.OrdinalIgnoreCase)));
        }

        private static string ParticipantName(MailParticipantModel person)
        {
            string name = VisibleNames(person.Name);
            if (name.Length > 0)
                return name;

            return person.IsSelf
                ? Translations.ImsMail_You
                : VisibleNames(person.Address);
        }

        private static string MessageNames(MailMessageModel message, string role, string fallback)
        {
            MailParticipantModel[] people = message.Participants.Where(person => person.Role == role).ToArray();
            if (people.Length == 0)
                return VisibleNames(fallback);

            IEnumerable<string> names = people.Select(ParticipantName);
            return string.Join("; ", names.Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
        }

        private static string RowName(MailConversationSummaryModel item)
        {
            if (item.DisplayParticipant is MailParticipantModel participant)
            {
                string name = ParticipantName(participant);
                if (name.Length > 0)
                    return name;
            }
            return PrimaryParticipant(VisibleNames(item.Participants));
        }

        private static string PrimaryParticipant(string participants)
        {
            if (string.IsNullOrWhiteSpace(participants))
                return Translations.Common_Unknown;

            return participants.Split(';', 2, StringSplitOptions.TrimEntries)[0];
        }

        private static string ParticipantInitials(string participants)
        {
            string name = PrimaryParticipant(participants).Split('@', 2)[0];
            char[] initials = name.Split([' ', '.', '_', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Take(2).Select(part => char.ToUpperInvariant(part[0])).ToArray();
            return new string(initials);
        }

        private static PaginationModel<MailConversationSummaryModel> EmptyMailbox() => new() { CurrentPage = 1, PageSize = 10, Items = [] };
        private static string FolderLabel(MailFolder folder) => folder switch
        {
            MailFolder.Inbox => Translations.ImsMail_Inbox,
            MailFolder.Drafts => Translations.ImsMail_Drafts,
            MailFolder.Sent => Translations.ImsMail_Sent,
            MailFolder.Deleted => Translations.ImsMail_Deleted,
            MailFolder.Junk => Translations.ImsMail_Junk,
            MailFolder.Archive => Translations.ImsMail_Archive,
            _ => string.Empty
        };
        private static string FolderIcon(MailFolder folder) => folder switch
        {
            MailFolder.Inbox => "fa-solid fa-inbox",
            MailFolder.Drafts => "fa-regular fa-pen-to-square",
            MailFolder.Sent => "fa-regular fa-paper-plane",
            MailFolder.Deleted => "fa-regular fa-trash-can",
            MailFolder.Junk => "fa-solid fa-ban",
            MailFolder.Archive => "fa-solid fa-box-archive",
            _ => string.Empty
        };
        private static string FolderFeature(MailFolder folder) => folder switch
        {
            MailFolder.Inbox => UiFeatureIds.IMS_MAIL_INBOX,
            MailFolder.Drafts => UiFeatureIds.IMS_MAIL_DRAFTS,
            MailFolder.Sent => UiFeatureIds.IMS_MAIL_SENT,
            MailFolder.Deleted => UiFeatureIds.IMS_MAIL_DELETED,
            MailFolder.Junk => UiFeatureIds.IMS_MAIL_JUNK,
            MailFolder.Archive => UiFeatureIds.IMS_MAIL_ARCHIVE,
            _ => UiFeatureIds.IMS_MAIL_NAVIGATION
        };
        private string FolderClass(MailFolder folder) => folder == _folder
            ? "ims-mail__folder--active"
            : string.Empty;
        private string? FolderAria(MailFolder folder) => folder == _folder
            ? "page"
            : null;
        private static string ErrorText<T>(ServiceResult<T> result) => result.ErrorCode switch
        {
            ErrorCode.NotFound or ErrorCode.Forbidden or ErrorCode.MethodNotAllowed or ErrorCode.NotImplemented => Translations.ImsMail_Unavailable,
            _ => Translations.ImsMail_OperationFailed
        };

        internal static TabItemModel CreateTab()
        {
            return new TabItemModel
            {
                Name = Constants.Tabs.IMS_MAIL,
                Title = Translations.ImsMail_Title,
                Icon = "fa-solid fa-envelope",
                CanBeClosed = true,
                Content = builder =>
                {
                    builder.OpenComponent<ImsMail>(0);
                    builder.CloseComponent();
                }
            }.WithComponentPersistence(typeof(ImsMail));
        }

        protected override async Task OnInitializedAsync()
        {
            if (InboxRequested.HasDelegate)
            {
                _allowed = await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_DASHBOARD_INBOX);
                if (_allowed)
                    await LoadMailboxAsync();
                return;
            }

            Authentication.AuthenticationStateChanged += AuthenticationChanged;
            TabService.TabsChanged += OnWorkspaceTabsChanged;
            ComposeCoordinator.Changed += ComposerChanged;
            ComposeCoordinator.MessageSent += MessageSent;
            ComposerChanged();
            _userKey = UserKey(await Authentication.GetAuthenticationStateAsync());
            _canMove = await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_MOVE_FOLDER);
            _allowed = await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_NAVIGATION);
            if (!_allowed)
                _loading = false;
            else if (HasInboxRequest)
                await OpenInboxSelectionAsync();
            else
                await LoadMailboxAsync();
        }

        private void OpenHelp()
        {
            if (!TabService.TryOpenContactUs())
                ShowTabLimitWarning();
        }

        private bool HasInboxRequest => WorkspaceTab?.State is MailFolder.Inbox or MailConversationSummaryModel;

        private void OnWorkspaceTabsChanged()
        {
            if (IsDisposed || !_allowed || !HasInboxRequest)
                return;

            _ = InvokeAsync(async () =>
            {
                if (IsDisposed || !_allowed || !HasInboxRequest)
                    return;

                Task opening = OpenInboxSelectionAsync();
                StateHasChanged();
                await opening;
                if (!IsDisposed)
                    StateHasChanged();
            });
        }

        private async Task OpenInboxSelectionAsync()
        {
            MailConversationSummaryModel? item = WorkspaceTab?.State as MailConversationSummaryModel;
            if (WorkspaceTab is not null)
                WorkspaceTab.State = null;

            EndDrag();
            _searchVersion++;
            if (item is null || _folder != MailFolder.Inbox || _search.Length > 0)
            {
                _folder = MailFolder.Inbox;
                _search = string.Empty;
                _mailbox = new() { CurrentPage = 1, PageSize = _mailbox.PageSize, Items = [] };
            }

            BackToList();
            if (EmbeddedSession is MessageComposeSession embedded)
            {
                ComposeCoordinator.PopOut(embedded.Id);
                ComposeCoordinator.SetMinimized(embedded.Id, true);
            }

            if (item is null)
                await LoadMailboxAsync();
            else
                await Task.WhenAll(LoadMailboxAsync(), OpenItemAsync(item));
        }

        private static string UserKey(AuthenticationState state) => $"{state.User.Identity?.IsAuthenticated}:{state.User.FindFirst(ClaimTypes.COMPANY)?.Value}:{state.User.FindFirst(ClaimTypes.USER_ID)?.Value}";

        private void AuthenticationChanged(Task<AuthenticationState> state)
        {
            if (IsDisposed)
                return;
            _ = InvokeAsync(async () =>
            {
                string key = UserKey(await state);
                if (IsDisposed)
                    return;
                bool scopeChanged = key != _userKey;
                _allowed = await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_NAVIGATION);
                if (IsDisposed)
                    return;
                _canMove = await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_MOVE_FOLDER);
                EndDrag();
                CloseMenu();
                if (scopeChanged || !_allowed)
                {
                    if (WorkspaceTab is not null)
                        WorkspaceTab.State = null;
                    if (EmbeddedSession is MessageComposeSession embedded)
                        ComposeCoordinator.Close(embedded.Id);
                    _userKey = key;
                    _loadVersion++;
                    _threadVersion++;
                    _searchVersion++;
                    _lifetime.Cancel();
                    _lifetime.Dispose();
                    _lifetime = new();
                    _updatingReadStates.Clear();
                    _unreadCountRequest?.Cancel();
                    _inboxUnreadCount = null;
                    _mailbox = EmptyMailbox();
                    _folder = MailFolder.Inbox;
                    _conversation = null;
                    _activeItem = null;
                    _search = string.Empty;
                    _historyPage = 1;
                    _historySize = 10;
                    _listError = null;
                    _detailError = null;
                    _threadLoading = false;
                    _moving = false;
                    _loading = false;
                    if (_allowed)
                        await LoadMailboxAsync();
                }
                StateHasChanged();
            });
        }

        internal Task RefreshInboxAsync() => InvokeAsync(async () =>
        {
            if (IsDisposed)
                return;
            Task loading = LoadMailboxAsync();
            StateHasChanged();
            await loading;
            if (!IsDisposed)
                StateHasChanged();
        });

        private async Task LoadMailboxAsync(bool refreshUnreadCount = true, bool keepRowsVisible = false)
        {
            int version = ++_loadVersion;
            if (!await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_NAVIGATION) || IsDisposed || version != _loadVersion)
                return;
            if (!keepRowsVisible)
                CloseMenu();
            if (refreshUnreadCount || _folder != MailFolder.Inbox || !_inboxUnreadCount.HasValue)
                _unreadCountRequest?.Cancel();
            if (!keepRowsVisible)
                _loading = true;
            _listError = null;
            try
            {
                if (!HasConversationList)
                    return;
                MailboxFilterModel filters = new()
                {
                    Search = _search,
                    Folder = _folder,
                    Page = _mailbox.CurrentPage,
                    PageSize = _mailbox.PageSize
                };
                ServiceResult<PaginationModel<MailConversationSummaryModel>> result = await CommunicationService.GetMailboxAsync(filters, _lifetime.Token);
                if (version != _loadVersion || IsDisposed)
                    return;
                if (result.HasError)
                {
                    if (keepRowsVisible)
                        return;
                    _listError = InboxRequested.HasDelegate
                        ? Translations.ImsMail_InboxLoadFailed
                        : ErrorText(result);
                    _mailbox.Items = [];
                    return;
                }
                _mailbox = result.Value;
                _mailbox.Items ??= [];
                if (_activeItem is not null)
                    _activeItem = _mailbox.Items.FirstOrDefault(item => item.ConversationId == _activeItem.ConversationId) ?? _activeItem;
                if (_mailbox.Items.Count == 0 && _mailbox.CurrentPage > Math.Max(1, _mailbox.TotalPages))
                {
                    _mailbox.CurrentPage = Math.Max(1, _mailbox.TotalPages);
                    await LoadMailboxAsync();
                }
                else if (_folder == MailFolder.Inbox && (refreshUnreadCount || !_inboxUnreadCount.HasValue))
                {
                    PaginationModel<MailConversationSummaryModel>? completeInbox = _search.Length == 0 && _mailbox.TotalPages <= 1
                        ? _mailbox
                        : null;
                    _ = RefreshUnreadCountAsync(completeInbox, version);
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            {
                if (version == _loadVersion && !IsDisposed && !keepRowsVisible)
                    _listError = Translations.ImsMail_OperationFailed;
            }
            finally
            {
                if (version == _loadVersion)
                    _loading = false;
            }
        }

        private async Task RefreshUnreadCountAsync(PaginationModel<MailConversationSummaryModel>? completeInbox, int version)
        {
            using CancellationTokenSource request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _unreadCountRequest = request;
            try
            {
                int? count = await CommunicationService.GetInboxUnreadCountAsync(completeInbox, request.Token);
                if (!request.IsCancellationRequested && version == _loadVersion && !IsDisposed)
                {
                    _inboxUnreadCount = count;
                    StateHasChanged();
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            {
                if (!request.IsCancellationRequested && version == _loadVersion && !IsDisposed)
                {
                    _inboxUnreadCount = null;
                    StateHasChanged();
                }
            }
            finally
            {
                if (ReferenceEquals(_unreadCountRequest, request))
                    _unreadCountRequest = null;
            }
        }

        private async Task ChangeFolderAsync(MailFolder folder)
        {
            if (folder == _folder || !Enum.IsDefined(folder) || !await FeatureAccess.IsAvailableAsync(FolderFeature(folder)) || IsDisposed)
                return;
            EndDrag();
            _folder = folder;
            _loadVersion++;
            _searchVersion++;
            BackToList();
            _mailbox = new() { CurrentPage = 1, PageSize = _mailbox.PageSize, Items = [] };
            await LoadMailboxAsync();
        }

        private bool CanDrop(MailFolder folder) => CanDragConversation && _draggedConversationId.HasValue && folder != _folder && MoveFolders.Contains(folder);

        private void EndDrag()
        {
            _draggedConversationId = null;
            _hoveredFolder = null;
        }

        private Task DropConversationAsync(MailFolder folder)
        {
            if (!CanDrop(folder) || _draggedConversationId is not Guid conversationId)
                return Task.CompletedTask;
            EndDrag();
            return MoveConversationAsync(conversationId, folder);
        }

        private async Task MoveConversationAsync(Guid conversationId, MailFolder? destination)
        {
            if (_moving || IsDisposed)
                return;
            if (destination.HasValue && (!MoveFolders.Contains(destination.Value) || destination == _folder))
                return;
            if (!destination.HasValue && !CanRestoreFolder)
                return;

            MailFolder sourceFolder = _folder;
            CancellationToken token = _lifetime.Token;
            _moving = true;
            try
            {
                string feature = UiFeatureIds.IMS_MAIL_MOVE_FOLDER;
                if (!destination.HasValue)
                    feature = UiFeatureIds.IMS_MAIL_RESTORE_FOLDER;
                if (!await FeatureAccess.IsAvailableAsync(feature) || token.IsCancellationRequested || IsDisposed)
                    return;

                ServiceResult<HttpResponseMessage> result = await CommunicationService.SetConversationFolderAsync(conversationId, destination, token);
                if (token.IsCancellationRequested || IsDisposed)
                    return;
                if (result.HasError)
                {
                    ShowErrorToast(Translations.ImsMail_Title, ErrorText(result));
                    return;
                }

                using HttpResponseMessage response = result.Value;
                if (_folder == sourceFolder && _activeItem?.ConversationId == conversationId)
                    BackToList();
                await LoadMailboxAsync();
            }
            catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            {
                if (!token.IsCancellationRequested && !IsDisposed)
                    ShowErrorToast(Translations.ImsMail_Title, Translations.ImsMail_OperationFailed);
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    _moving = false;
            }
        }

        private async Task SearchAsync(ChangeEventArgs args)
        {
            _search = args.Value?.ToString() ?? string.Empty;
            int version = ++_searchVersion;
            _loadVersion++;
            try
            {
                await Task.Delay(SEARCH_DELAY_MILLISECONDS, _lifetime.Token);
                if (version != _searchVersion || IsDisposed)
                    return;
                _mailbox.CurrentPage = 1;
                await LoadMailboxAsync(refreshUnreadCount: false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task ChangePageAsync(int page)
        {
            _mailbox.CurrentPage = page;
            await LoadMailboxAsync(refreshUnreadCount: false);
        }

        private async Task ChangePageSizeAsync(int size)
        {
            _mailbox.PageSize = size;
            await ChangePageAsync(1);
        }

        private void CloseMenu()
        {
            _menuPosition = null;
            _menuItems = [];
        }

        private async Task ShowMenuAsync(MailConversationSummaryModel item, MouseEventArgs args)
        {
            if (InboxRequested.HasDelegate)
                return;

            CloseMenu();
            int version = _loadVersion;
            Guid id = item.ConversationId;
            List<RightClickMenuItem<Func<Task>>> items = [];
            if (await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_REPLY))
                items.Add(new(Translations.ImsMail_Reply, () => ReplyFromListAsync(id, MailConstants.REPLY), "fa-solid fa-reply"));
            if (await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_REPLY_ALL))
                items.Add(new(Translations.ImsMail_ReplyAll, () => ReplyFromListAsync(id, MailConstants.REPLY_ALL), "fa-solid fa-reply-all"));
            if (_canMove)
            {
                List<RightClickMenuItem<Func<Task>>> destinations = [];
                foreach (MailFolder destination in MoveFolders)
                {
                    if (destination != _folder)
                        destinations.Add(new(FolderLabel(destination), () => MoveConversationAsync(id, destination), FolderIcon(destination)));
                }
                items.Add(new(Translations.ImsMail_MoveTo, () => Task.CompletedTask, "fa-solid fa-folder-open",
                    Disabled: _moving, CloseOnSelect: false, TrailingIconClass: "fa-solid fa-chevron-right", Children: destinations));
            }
            if (_folder == MailFolder.Inbox && !item.HasUnreadMessages && await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_MARK_UNREAD))
                items.Add(new(Translations.ImsMail_Unread, () => SetReadStateAsync(id, null, true), "fa-solid fa-envelope"));

            if (IsDisposed || version != _loadVersion || items.Count == 0)
                return;

            _menuItems = items;
            _menuPosition = args;
        }

        private async Task ReplyFromListAsync(Guid id, string action)
        {
            MailFolder folder = _folder;
            CancellationToken token = _lifetime.Token;
            try
            {
                ServiceResult<MailConversationModel> result = await CommunicationService.GetConversationAsync(id, 1, 1, folder, token);
                if (token.IsCancellationRequested || IsDisposed || _folder != folder)
                    return;
                if (result.HasError)
                {
                    ShowErrorToast(Translations.ImsMail_Title, ErrorText(result));
                    return;
                }

                MailMessageModel? message = result.Value.Messages.Items?.FirstOrDefault();
                if (result.Value.ConversationId != id || message is null || !message.CanReply)
                {
                    ShowErrorToast(Translations.ImsMail_Title, Translations.ImsMail_Unavailable);
                    return;
                }
                await ComposeActionAsync(id, message, action);
            }
            catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            {
                if (!IsDisposed)
                    ShowErrorToast(Translations.ImsMail_Title, Translations.ImsMail_OperationFailed);
            }
        }

        private async Task OpenItemAsync(MailConversationSummaryModel item)
        {
            if (InboxRequested.HasDelegate)
            {
                await InboxRequested.InvokeAsync(item);
                return;
            }

            _activeItem = item;
            _conversation = null;
            _historyPage = 1;
            await LoadThreadAsync(markConversationSeen: item.HasUnreadMessages && _folder == MailFolder.Inbox);
        }

        private Task LoadThreadAsync() => LoadThreadAsync(markConversationSeen: false);

        private async Task LoadThreadAsync(bool markConversationSeen, bool afterReply = false)
        {
            if (IsDisposed || _activeItem is null)
                return;

            Guid id = _activeItem.ConversationId;
            int version = ++_threadVersion;
            _threadLoading = true;
            _scrollToReply = afterReply;
            _detailError = null;
            StateHasChanged();
            try
            {
                if (!await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_NAVIGATION) || IsDisposed || version != _threadVersion)
                    return;

                ServiceResult<MailConversationModel> result = await CommunicationService.GetConversationAsync(id, _historyPage, _historySize, _folder, _lifetime.Token);
                if (version != _threadVersion || IsDisposed)
                    return;
                if (result.HasError)
                {
                    _conversation = null;
                    _detailError = ErrorText(result);
                    return;
                }

                _reactionPicker = null;
                _reactions.Clear();
                foreach (MailMessageModel mail in result.Value.Messages.Items ?? [])
                {
                    try
                    {
                        string? reaction = await Storage.GetItemAsync<string>(ReactionKey(id, mail.MessageKey));
                        if (version != _threadVersion || IsDisposed)
                            return;
                        if (reaction is not null && Reactions.Contains(reaction))
                            _reactions[mail.MessageKey] = reaction;
                    }
                    catch (Microsoft.JSInterop.JSException)
                    {
                        break;
                    }
                }
                if (version != _threadVersion || IsDisposed)
                    return;
                _conversation = result.Value;
                _conversation.Messages.Items ??= [];
                _expandedMessages.Clear();
                _expandedMessages.UnionWith(_conversation.Messages.Items.Select(message => message.MessageKey));
                _pendingReadMessage = LatestMessage;

                if (markConversationSeen && await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_MARK_SEEN) && version == _threadVersion && !IsDisposed)
                {
                    _pendingReadMessage = null;
                    ServiceResult<HttpResponseMessage> seen = await CommunicationService.MarkConversationSeenAsync(id, _lifetime.Token);
                    using HttpResponseMessage? response = seen.Value;
                    if (IsDisposed)
                        return;
                    if (seen.HasError)
                    {
                        if (version == _threadVersion)
                            ShowErrorToast(Translations.ImsMail_Title, ErrorText(seen));
                        return;
                    }
                    foreach (MailMessageModel message in result.Value.Messages.Items ?? [])
                        message.IsUnread = false;
                    await LoadMailboxAsync(keepRowsVisible: true);
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            {
                if (version == _threadVersion && !IsDisposed)
                    _detailError = Translations.ImsMail_OperationFailed;
            }
            finally
            {
                if (version == _threadVersion)
                    _threadLoading = false;
            }
        }

        protected override async Task OnAfterRenderAsync(bool firstRender)
        {
            if (!IsDisposed && !_refreshingStatus && !InboxRequested.HasDelegate && HasPendingMail)
                _ = RefreshStatusAsync(_lifetime.Token);

            if (_pendingReadMessage is null || _conversation is null || _threadLoading || EmbeddedSession is not null)
                return;

            MailMessageModel message = _pendingReadMessage;
            _pendingReadMessage = null;
            if (_expandedMessages.Contains(message.MessageKey) && await SetReadStateAsync(message, isUnread: false))
                StateHasChanged();
        }

        private bool AllMessagesExpanded => Messages.All(message => _expandedMessages.Contains(message.MessageKey));

        private string ToggleAllIcon => AllMessagesExpanded
            ? "fa-solid fa-compress"
            : "fa-solid fa-expand";

        private string ToggleAllLabel => AllMessagesExpanded
            ? Translations.ImsMail_CollapseAll
            : Translations.ImsMail_ExpandAll;

        private async Task ToggleAllMessagesAsync()
        {
            if (AllMessagesExpanded)
            {
                _expandedMessages.Clear();
                return;
            }

            int version = _threadVersion;
            MailMessageModel[] collapsed = Messages.Where(message => !_expandedMessages.Contains(message.MessageKey)).ToArray();
            _expandedMessages.UnionWith(collapsed.Select(message => message.MessageKey));
            foreach (MailMessageModel message in collapsed)
            {
                if (version != _threadVersion || !_expandedMessages.Contains(message.MessageKey))
                    return;

                await SetReadStateAsync(message, isUnread: false);
            }
        }

        private async Task ToggleMessageAsync(MailMessageModel message)
        {
            if (_expandedMessages.Remove(message.MessageKey))
                return;

            _expandedMessages.Add(message.MessageKey);
            await SetReadStateAsync(message, isUnread: false);
        }

        private Task<bool> SetReadStateAsync(MailMessageModel message, bool isUnread)
        {
            if (_conversation is null || IsDisposed || message.IsUnread == isUnread
                || (isUnread && !message.CanMarkUnread))
                return Task.FromResult(false);
            return SetReadStateAsync(_conversation.ConversationId, message.Id, isUnread, message);
        }

        private async Task<bool> SetReadStateAsync(Guid conversationId, long? messageId, bool isUnread, MailMessageModel? message = null)
        {
            if (IsDisposed || !_updatingReadStates.Add((conversationId, messageId)))
                return false;

            int version = _threadVersion;
            CancellationToken token = _lifetime.Token;
            string feature = isUnread
                ? UiFeatureIds.IMS_MAIL_MARK_UNREAD
                : UiFeatureIds.IMS_MAIL_MARK_SEEN;
            try
            {
                if (!await FeatureAccess.IsAvailableAsync(feature) || token.IsCancellationRequested || version != _threadVersion)
                    return false;

                long? targetId = messageId;
                if (!targetId.HasValue)
                {
                    int page = 1;
                    while (true)
                    {
                        ServiceResult<MailConversationModel> history = await CommunicationService.GetConversationAsync(conversationId, page, _historySize, MailFolder.Inbox, token);
                        if (token.IsCancellationRequested || IsDisposed || version != _threadVersion)
                            return false;
                        if (history.HasError)
                        {
                            ShowErrorToast(Translations.ImsMail_Title, Translations.ImsMail_UnreadHistoryFailed);
                            return false;
                        }

                        MailMessageModel? target = history.Value.Messages.Items.FirstOrDefault(item => item.CanMarkUnread);
                        if (target is not null)
                        {
                            targetId = target.Id;
                            break;
                        }
                        if (!history.Value.Messages.HasNextPage)
                        {
                            ShowErrorToast(Translations.ImsMail_Title, Translations.ImsMail_NoReceivedMessage);
                            return false;
                        }
                        page++;
                    }
                }
                ServiceResult<HttpResponseMessage> result = await CommunicationService.SetMessageSeenAsync(conversationId, targetId.Value, !isUnread, token);
                using HttpResponseMessage? response = result.Value;
                if (token.IsCancellationRequested || IsDisposed)
                    return false;
                if (result.HasError)
                {
                    if (version == _threadVersion)
                        ShowErrorToast(Translations.ImsMail_Title, ErrorText(result));
                    return false;
                }

                if (message is not null)
                    message.IsUnread = isUnread;
                if (isUnread && version == _threadVersion && _activeItem?.ConversationId == conversationId)
                    BackToList();
                await LoadMailboxAsync(keepRowsVisible: true);
                return !IsDisposed;
            }
            catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            {
                if (!token.IsCancellationRequested && version == _threadVersion && !IsDisposed)
                    ShowErrorToast(Translations.ImsMail_Title, Translations.ImsMail_OperationFailed);
                return false;
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    _updatingReadStates.Remove((conversationId, messageId));
            }
        }

        private async Task ChangeHistoryAsync(int page)
        {
            _historyPage = page;
            await LoadThreadAsync();
        }

        private async Task ChangeHistorySizeAsync(int size)
        {
            _historySize = size;
            await ChangeHistoryAsync(1);
        }

        private void ComposerChanged()
        {
            if (IsDisposed)
                return;

            foreach (MessageComposeSession session in ComposeCoordinator.Sessions.Where(session => session.IsRouted))
                ComposeCoordinator.AttachWorkspace(session.Id, UnsavedChangesTracker);
            _ = InvokeAsync(StateHasChanged);
        }

        private async Task NewEmailAsync()
        {
            if (!await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_CREATE) || IsDisposed)
                return;

            ComposeCoordinator.OpenRoutedEmail(embedded: true);
        }

        private async Task ComposeActionAsync(Guid conversationId, MailMessageModel message, string action)
        {
            string feature = action switch
            {
                MailConstants.REPLY => UiFeatureIds.IMS_MAIL_REPLY,
                MailConstants.REPLY_ALL => UiFeatureIds.IMS_MAIL_REPLY_ALL,
                MailConstants.FORWARD => UiFeatureIds.IMS_MAIL_FORWARD,
                _ => string.Empty
            };
            if (feature.Length == 0 || !await FeatureAccess.IsAvailableAsync(feature) || IsDisposed)
                return;
            if (action == MailConstants.FORWARD && !message.CanForward || action != MailConstants.FORWARD && !message.CanReply)
                return;

            string sender = MessageNames(message, MailConstants.SENDER, message.SenderName);
            if (string.IsNullOrWhiteSpace(sender))
                sender = Translations.Common_Unknown;

            ComposeCoordinator.OpenRoutedAction(conversationId, message, action, sender, DisplaySubject(message.Subject));
        }

        private static bool IsPending(string? status) => status is MailConstants.PENDING or MailConstants.SCHEDULED;
        private bool HasPendingThread => _conversation?.Messages.Items.Any(message => IsPending(message.DeliveryStatus)) == true;
        private bool HasPendingMail => HasPendingThread || (_folder == MailFolder.Sent && _mailbox.Items.Any(item => IsPending(item.DeliveryStatus)));

        private bool CanRefreshStatus => !_loading && !_threadLoading && !_moving && _updatingReadStates.Count == 0 && EmbeddedSession is null;

        private async Task RefreshPendingThreadAsync(CancellationToken token)
        {
            if (_conversation is null || !HasPendingThread)
                return;

            int version = _threadVersion;
            Guid id = _conversation.ConversationId;
            if (!await FeatureAccess.IsAvailableAsync(UiFeatureIds.IMS_MAIL_NAVIGATION) || token.IsCancellationRequested || version != _threadVersion)
                return;

            ServiceResult<MailConversationModel> result = await CommunicationService.GetConversationAsync(id, _historyPage, _historySize, _folder, token);
            if (result.HasError || token.IsCancellationRequested || version != _threadVersion || !CanRefreshStatus)
                return;

            HashSet<long> collapsed = Messages.Select(message => message.MessageKey).Except(_expandedMessages).ToHashSet();
            _conversation = result.Value;
            _conversation.Messages.Items ??= [];
            _expandedMessages.Clear();
            _expandedMessages.UnionWith(Messages.Select(message => message.MessageKey).Except(collapsed));
        }

        private async Task RefreshStatusAsync(CancellationToken token)
        {
            _refreshingStatus = true;
            try
            {
                while (!token.IsCancellationRequested && HasPendingMail)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), token);
                    if (!CanRefreshStatus || !HasPendingMail)
                        continue;

                    int listVersion = _loadVersion;
                    try
                    {
                        await RefreshPendingThreadAsync(token);
                    }
                    catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
                    {
                        continue;
                    }
                    if (!token.IsCancellationRequested && listVersion == _loadVersion && CanRefreshStatus && _folder == MailFolder.Sent)
                        await LoadMailboxAsync(refreshUnreadCount: false, keepRowsVisible: true);
                    if (!token.IsCancellationRequested)
                        StateHasChanged();
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            finally
            {
                _refreshingStatus = false;
            }
        }

        private void MessageSent(MessageComposeSession session)
        {
            if (!session.IsRouted || IsDisposed)
                return;

            _ = InvokeAsync(async () =>
            {
                int listVersion = _loadVersion;
                if (session.Draft is EmailDraft { IsReply: true, ConversationId: Guid id } && _activeItem?.ConversationId == id)
                {
                    _historyPage = 1;
                    await LoadThreadAsync(markConversationSeen: false, afterReply: true);
                    if (!IsDisposed)
                        StateHasChanged();
                }
                if (IsDisposed || listVersion != _loadVersion)
                    return;
                if (_folder == MailFolder.Sent)
                    _mailbox.CurrentPage = 1;
                await LoadMailboxAsync(keepRowsVisible: true);
                if (!IsDisposed)
                    StateHasChanged();
            });
        }

        private async Task RefreshAsync()
        {
            try
            {
                await LoadMailboxAsync();
                if (!IsDisposed && _activeItem is not null)
                    await LoadThreadAsync();
            }
            finally
            {
                if (!IsDisposed)
                    StateHasChanged();
            }
        }

        private void BackToList()
        {
            _pendingReadMessage = null;
            _activeItem = null;
            _conversation = null;
            _detailError = null;
            _threadLoading = false;
            _threadVersion++;
        }

        public override void Dispose()
        {
            Authentication.AuthenticationStateChanged -= AuthenticationChanged;
            TabService.TabsChanged -= OnWorkspaceTabsChanged;
            ComposeCoordinator.Changed -= ComposerChanged;
            ComposeCoordinator.MessageSent -= MessageSent;
            if (!InboxRequested.HasDelegate && WorkspaceTab is not null && !TabService.Tabs.Contains(WorkspaceTab) && EmbeddedSession is MessageComposeSession embedded)
                ComposeCoordinator.Close(embedded.Id);
            _loadVersion++;
            _threadVersion++;
            _searchVersion++;
            _lifetime.Cancel();
            _lifetime.Dispose();
            base.Dispose();
        }
    }
}
