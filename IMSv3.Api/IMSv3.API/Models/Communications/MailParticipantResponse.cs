using IMSv3.Application.DTOs.Communications;

namespace IMSv3.API.Models.Communications
{
    public sealed class MailParticipantResponse
    {
        public string Role { get; set; } = string.Empty;
        public string? RecipientType { get; set; }
        public int? RecipientId { get; set; }
        public string? Name { get; set; }
        public string? Address { get; set; }
        public bool IsSelf { get; set; }

        public static explicit operator MailParticipantResponse(MailParticipantDto dto) => new()
        {
            Role = dto.Role,
            RecipientType = dto.RecipientType,
            RecipientId = dto.RecipientId,
            Name = dto.Name,
            Address = dto.Address,
            IsSelf = dto.IsSelf
        };
    }
}
