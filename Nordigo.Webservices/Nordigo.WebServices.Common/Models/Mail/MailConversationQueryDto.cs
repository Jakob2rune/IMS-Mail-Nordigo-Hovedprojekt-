using System.ComponentModel.DataAnnotations;

namespace Nordigo.WebServices.Common.Models.Mail
{
    public abstract class MailConversationQueryDto
    {
        public const int MAX_PAGE_SIZE = 30;

        [Required]
        public string Company { get; set; }

        [Range(1, long.MaxValue)]
        public long AgentId { get; set; }

        [Range(1, int.MaxValue)]
        public int Page { get; set; } = 1;

        [Range(1, MAX_PAGE_SIZE)]
        public int PageSize { get; set; } = 10;

        public bool SentOnly { get; set; }

        [RegularExpression("Inbox|Sent|Archived|Junk|Deleted")]
        public string Folder { get; set; }
    }
}
