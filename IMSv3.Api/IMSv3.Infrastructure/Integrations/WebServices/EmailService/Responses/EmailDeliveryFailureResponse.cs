namespace IMSv3.Infrastructure.Integrations.WebServices.EmailService.Responses
{
    internal sealed class EmailDeliveryFailureResponse
    {
        public bool IsPartial { get; set; }
        public List<string> FailedRecipients { get; set; } = [];
    }
}
