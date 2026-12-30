using System;

namespace Nordigo.WebServices.Repositories.Domains.IMS.Models
{
    public class EmailConversation
    {
        public Guid Id { get; set; }
        public long RecipientId { get; set; }
        public string RecipientType { get; set; }
        public string Subject { get; set; }
    }
}
