using OpenAI.RealtimeConversation;

namespace FunkyPhone
{
    internal class ConversationItem
    {
        public string Id { get; set; } = string.Empty;
        public string PrevId { get; set; } = string.Empty;
        public ConversationMessageRole? Party { get; set; }
        public DateTime Created { get; set; }
        public DateTime? Finished { get; set; }
        public string Transcript { get; set; } = string.Empty;

        public override string ToString()
        {
            return $"[{Created:G}] {Party}: {Transcript}";
        }

        public bool Notified { get; set; }
    }
}
