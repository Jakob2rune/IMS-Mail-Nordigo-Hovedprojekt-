namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class SmsDraft : MessageDraft
    {
        public List<string> Recipients { get; } = [];
        public string Message { get; set; } = string.Empty;
        public int? PolicyId { get; set; }
        public int? ClaimId { get; set; }
    }
}
