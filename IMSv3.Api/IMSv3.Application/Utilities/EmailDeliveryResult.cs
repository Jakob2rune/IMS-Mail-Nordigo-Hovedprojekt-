namespace IMSv3.Application.Utilities
{
    public sealed class EmailDeliveryResult : ServiceResult
    {
        public List<string> FailedRecipients { get; }

        public EmailDeliveryResult(List<string> failedRecipients, bool isPartial) : base(isPartial ? ServiceErrorCode.PartialExternalDelivery : ServiceErrorCode.ExternalServiceError, (isPartial ? "Partial email delivery. Failed recipients: " : "Email delivery failed for recipients: ") + string.Join(", ", failedRecipients))
        {
            FailedRecipients = failedRecipients;
        }
    }
}
