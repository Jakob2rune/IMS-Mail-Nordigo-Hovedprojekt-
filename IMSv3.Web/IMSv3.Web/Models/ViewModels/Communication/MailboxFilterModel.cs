using IMSv3.Web.Models.Constants;

namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MailboxFilterModel : FilterModel
    {
        public string Search { get; set; } = string.Empty;
        public MailFolder Folder { get; set; } = MailFolder.Inbox;
    }
}
