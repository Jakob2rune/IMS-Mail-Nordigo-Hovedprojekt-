using System.Collections.Generic;
using Nordigo.WebServices.Common.Enums;

namespace Nordigo.WebServices.Common.Models
{
    public sealed class EmailDeliveryResult : ServiceResult<bool>
    {
        public List<string> FailedRecipients { get; }
        public bool IsPartial => ErrorCodeType == ErrorCodeType.PartialEmailDelivery;

        public EmailDeliveryResult(List<string> failedRecipients, bool isPartial)
            : base(
                isPartial
                    ? ErrorCodeType.PartialEmailDelivery
                    : ErrorCodeType.SmtpMailboxUnavailable,
                (isPartial
                    ? "Partial email delivery. Failed recipients: "
                    : "Email delivery failed for recipients: ") + string.Join(", ", failedRecipients))
        {
            FailedRecipients = failedRecipients;
        }
    }
}
