namespace IMSv3.Domain.Filtering.Communications
{
    public static class MailFolderNames
    {
        public const string INBOX = "Inbox";
        public const string SENT = "Sent";
        public const string ARCHIVED = "Archived";
        public const string JUNK = "Junk";
        public const string DELETED = "Deleted";
        public const string DEFAULT = "Default";

        public static bool IsMailboxFolder(string? folder) => folder is null or INBOX or SENT or ARCHIVED or JUNK or DELETED;
    }
}
