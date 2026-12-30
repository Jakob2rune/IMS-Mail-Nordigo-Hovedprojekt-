namespace IMSv3.Application.DTOs.Communications
{
    public sealed class MailParticipantDto
    {
        public string Role { get; set; } = string.Empty;
        public string? RecipientType { get; set; }
        public int? RecipientId { get; set; }
        public long? LegacyRecipientId { get; set; }
        public string? Name { get; set; }
        public string? Address { get; set; }
        public bool IsSelf { get; set; }
    }
}
