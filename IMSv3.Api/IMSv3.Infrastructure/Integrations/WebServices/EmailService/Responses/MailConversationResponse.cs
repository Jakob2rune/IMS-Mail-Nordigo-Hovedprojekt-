using IMSv3.Infrastructure.Integrations.WebServices.Responses;

namespace IMSv3.Infrastructure.Integrations.WebServices.EmailService.Responses
{
    internal sealed class MailConversationResponse
    {
        public Guid ConversationId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public PaginatedResponse<RoutedEmailResponse> Messages { get; set; } = new();
    }
}
