using System.ComponentModel.DataAnnotations.Schema;

namespace IMSv3.Domain.AntiCorruption.Entities
{
    [Table("FirmaConfig", Schema = "dbo")]
    public sealed class FirmaConfig
    {
        [Column("SMSAfsender")]
        public string? FromSender { get; set; }

        [Column("EmailSignatur")]
        public string? EmailSignature { get; set; }

        [Column("EmailRoutingTenantId")]
        public Guid? EmailRoutingTenantId { get; set; }

        [Column("EmailRoutingMailboxId")]
        public Guid? EmailRoutingMailboxId { get; set; }

        [Column("EmailRoutingMailboxAddress")]
        public string? EmailRoutingMailboxAddress { get; set; }
    }
}
