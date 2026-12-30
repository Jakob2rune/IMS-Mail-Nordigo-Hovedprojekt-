using IMSv3.Web.Models.Constants;

namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MailParticipantModel
    {
        public string Role { get; set; } = string.Empty;
        public string? RecipientType { get; set; }
        public int? RecipientId { get; set; }
        public string? Name { get; set; }
        public string? Address { get; set; }
        public bool IsSelf { get; set; }
        public bool HasRoutingIdentity => RecipientType is (MailConstants.CUSTOMER or MailConstants.AGENT) && RecipientId is > 0;
    }
}
