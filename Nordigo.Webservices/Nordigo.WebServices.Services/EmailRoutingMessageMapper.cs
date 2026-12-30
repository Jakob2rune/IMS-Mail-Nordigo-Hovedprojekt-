using Nordigo.WebServices.Common.Models;
using Nordigo.WebServices.Common.Models.Mail;
using System;
using System.Collections.Generic;
using System.Text.Json;
using ImsEmail = Nordigo.WebServices.Repositories.Domains.IMS.Models.Email;

namespace Nordigo.WebServices.Services
{
    internal static class EmailRoutingMessageMapper
    {
        private const string SUBMISSION_MESSAGE_ID = "submissionMessageId";
        private const string FROM = "from";
        private const string EMAIL_ADDRESS = "emailAddress";
        private const string NAME = "name";
        private const string ADDRESS = "address";
        private const string SUBJECT = "subject";
        private const string BODY = "body";
        private const string CONTENT = "content";
        private const string CONTENT_TYPE = "contentType";
        private const string HTML = "html";
        internal const string SENDER_ROLE = "Sender";
        internal const string TO_ROLE = "To";
        private const string CUSTOMER = "Customer";
        private const string AGENT = "Agent";
        private const string CC_ROLE = "Cc";

        public static RoutedEmailResponseDto Map(string json, ImsEmail delivery)
        {
            EmailResponseDto email = new EmailResponseDto
            {
                Id = delivery.Id,
                MailFrom = delivery.MailFrom,
                MailTo = delivery.MailTo,
                Cc = delivery.Cc,
                Subject = delivery.Subject,
                Body = delivery.Body,
                IsBodyHtml = delivery.IsBodyHtml
            };
            long? submissionMessageId = null;
            List<MailParticipantDto> participants = new List<MailParticipantDto>();
            if (!string.IsNullOrWhiteSpace(json))
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(json);
                    JsonElement root = document.RootElement;
                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        if (root.TryGetProperty(SUBMISSION_MESSAGE_ID, out JsonElement submission)
                            && submission.ValueKind == JsonValueKind.Number && submission.TryGetInt64(out long id) && id > 0)
                            submissionMessageId = id;

                        if (root.TryGetProperty(FROM, out JsonElement sender))
                        {
                            string senderName = DisplayName(sender);
                            email.MailFrom = senderName ?? email.MailFrom;
                            if (sender.ValueKind == JsonValueKind.Object && sender.TryGetProperty(EMAIL_ADDRESS, out JsonElement address))
                            {
                                participants.Add(new MailParticipantDto
                                {
                                    Role = SENDER_ROLE,
                                    Name = senderName,
                                    Address = Text(address, ADDRESS)
                                });
                            }
                        }

                        email.Subject = Text(root, SUBJECT) ?? email.Subject;
                        if (root.TryGetProperty(BODY, out JsonElement body) && Text(body, CONTENT) is string content)
                        {
                            email.Body = content;
                            email.IsBodyHtml = string.Equals(Text(body, CONTENT_TYPE), HTML, StringComparison.OrdinalIgnoreCase);
                        }
                    }
                }
                catch (JsonException)
                {
                }
            }

            if (participants.Count == 0 && !string.IsNullOrWhiteSpace(delivery.MailFrom))
            {
                participants.Add(new MailParticipantDto
                {
                    Role = SENDER_ROLE,
                    Name = delivery.MailFrom,
                    Address = delivery.MailFrom
                });
            }

            foreach ((string addresses, string role) in new[] { (delivery.MailTo, TO_ROLE), (delivery.Cc, CC_ROLE) })
            {
                foreach (string address in (addresses ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    participants.Add(new MailParticipantDto
                    {
                        Role = role,
                        Name = address,
                        Address = address
                    });
                }
            }

            return new RoutedEmailResponseDto
            {
                SubmissionMessageId = submissionMessageId,
                Email = email,
                Participants = participants.ToArray()
            };
        }

        public static void SetReplyParticipants(RoutedEmailResponseDto message, bool isSender, string conversationRecipientType, long conversationRecipientId)
        {
            string replyRole = isSender ? TO_ROLE : SENDER_ROLE;
            foreach (MailParticipantDto participant in message.Participants)
            {
                participant.IsSelf = isSender && participant.Role == SENDER_ROLE;
                if (participant.Role != replyRole)
                    continue;

                if (string.Equals(conversationRecipientType, CUSTOMER, StringComparison.OrdinalIgnoreCase))
                    participant.RecipientType = CUSTOMER;
                else if (string.Equals(conversationRecipientType, AGENT, StringComparison.OrdinalIgnoreCase))
                    participant.RecipientType = AGENT;
                else
                    continue;
                participant.LegacyRecipientId = conversationRecipientId;
            }
        }

        private static string DisplayName(JsonElement recipient)
        {
            if (recipient.ValueKind != JsonValueKind.Object || !recipient.TryGetProperty(EMAIL_ADDRESS, out JsonElement address))
                return null;

            string name = Text(address, NAME);
            return string.IsNullOrWhiteSpace(name) ? Text(address, ADDRESS) : name;
        }

        private static string Text(JsonElement element, string property)
        {
            if (element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty(property, out JsonElement value)
                && value.ValueKind == JsonValueKind.String)
                return value.GetString();

            return null;
        }
    }
}
