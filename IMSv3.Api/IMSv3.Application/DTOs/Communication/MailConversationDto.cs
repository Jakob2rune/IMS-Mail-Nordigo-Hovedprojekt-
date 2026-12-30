using IMSv3.Application.Utilities;

namespace IMSv3.Application.DTOs.Communications
{
    public sealed class MailConversationDto
    {
        public Guid ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public PaginatedResult<MailMessageDto> Messages { get; set; } = new([], 0);
    }
}
