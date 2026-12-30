using IMSv3.API.Utilities;
using IMSv3.API.Models.IMSv3.API.Models;
using IMSv3.Application.DTOs.Communications;
using IMSv3.Domain.Filtering.Communications;

namespace IMSv3.API.Models.Communications
{
    public sealed class MailConversationResponse
    {
        public PaginatedResponse<MailMessageResponse> Messages { get; set; }
        public Guid ConversationId { get; set; }
        public string Subject { get; set; }

        public MailConversationResponse(MailConversationDto dto, MailConversationFilterOptions filters)
        {
            Messages = dto.Messages.ToPaginatedResponse(
                message => (MailMessageResponse)message,
                filters.Page,
                filters.Max ?? 10,
                (null, null));
            Messages.CurrentPage = filters.Page;
            ConversationId = dto.ConversationId;
            Subject = dto.Subject;
        }
    }
}
