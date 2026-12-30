using System;

namespace Nordigo.WebServices.Common.Models.Mail
{
    public class MailConversationResponseDto
    {
        public Guid ConversationId { get; set; }
        public string Subject { get; set; }
        public PaginatedResponseDto<RoutedEmailResponseDto> Messages { get; set; }
    }
}
