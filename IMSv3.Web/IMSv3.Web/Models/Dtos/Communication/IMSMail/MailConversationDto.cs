using IMSv3.Web.Models.Dtos.Common;

namespace IMSv3.Web.Models.Dtos.Communication
{
    public sealed class MailConversationDto
    {
        public PaginatedResponseDto<MailMessageDto> Messages { get; set; } = new() { Items = [] };
        public Guid ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
    }
}
