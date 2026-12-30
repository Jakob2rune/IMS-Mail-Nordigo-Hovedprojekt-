namespace IMSv3.Web.Models.ViewModels.Communication
{
    public sealed class MessageComposerAttachment
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public required string Name { get; init; }
        public required string MediaType { get; init; }
        public required long Size { get; init; }
        public byte[] File { get; init; } = [];
        public string? Path { get; init; }
        public int? FileId { get; init; }
        public string? PreviewDataUrl { get; init; }
    }
}
