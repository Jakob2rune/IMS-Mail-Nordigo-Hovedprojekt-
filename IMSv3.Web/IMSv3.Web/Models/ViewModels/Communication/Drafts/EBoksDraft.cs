namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class EBoksDraft : MessageDraft
    {
        public string? ToRecipients { get; set; }
        public int? MainDocumentFileId { get; set; }
        public string? DocumentName { get; set; }
        public string? FailureDetail { get; set; }
        public int? PolicyId { get; set; }
        public int? ClaimId { get; set; }
    }
}
