using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace CodeChingu.Services
{
    public class SessionMessageDto
    {
        [JsonProperty("role")]
        public string Role { get; set; }

        [JsonProperty("content")]
        public string Content { get; set; }
    }

    public class PinnedContextDto
    {
        [JsonProperty("kind")]
        public string Kind { get; set; }

        [JsonProperty("filePath")]
        public string FilePath { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("language")]
        public string Language { get; set; }

        [JsonProperty("content")]
        public string Content { get; set; }

        [JsonProperty("selectionStartLine")]
        public int? SelectionStartLine { get; set; }

        [JsonProperty("selectionEndLine")]
        public int? SelectionEndLine { get; set; }
    }

    public class SessionDto
    {
        [JsonProperty("title")]
        public string Title { get; set; }

        [JsonProperty("draftPrompt")]
        public string DraftPrompt { get; set; }

        [JsonProperty("requestMode")]
        public string RequestMode { get; set; }

        [JsonProperty("reasoningEffort")]
        public string ReasoningEffort { get; set; }

        [JsonProperty("messages")]
        public List<SessionMessageDto> Messages { get; set; } = new List<SessionMessageDto>();

        [JsonProperty("pinnedContexts")]
        public List<PinnedContextDto> PinnedContexts { get; set; } = new List<PinnedContextDto>();

        [JsonProperty("displayText")]
        public string DisplayText { get; set; }
    }

    public class SessionStoreDto
    {
        [JsonProperty("sessions")]
        public List<SessionDto> Sessions { get; set; } = new List<SessionDto>();

        [JsonProperty("nextSessionNumber")]
        public int NextSessionNumber { get; set; } = 1;
    }

    public static class SessionPersistenceService
    {
        private static readonly string StoreDirectory =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodeChingu");

        private static readonly string StorePath =
            Path.Combine(StoreDirectory, "sessions.json");

        public static void Save(SessionStoreDto store)
        {
            try
            {
                if (!Directory.Exists(StoreDirectory))
                {
                    Directory.CreateDirectory(StoreDirectory);
                }

                var json = JsonConvert.SerializeObject(store, Formatting.Indented);
                var tmpPath = StorePath + ".tmp";
                File.WriteAllText(tmpPath, json, System.Text.Encoding.UTF8);
                File.Copy(tmpPath, StorePath, overwrite: true);
                File.Delete(tmpPath);
            }
            catch
            {
            }
        }

        public static SessionStoreDto Load()
        {
            try
            {
                if (!File.Exists(StorePath))
                {
                    return new SessionStoreDto();
                }

                var json = File.ReadAllText(StorePath, System.Text.Encoding.UTF8);
                return JsonConvert.DeserializeObject<SessionStoreDto>(json) ?? new SessionStoreDto();
            }
            catch
            {
                return new SessionStoreDto();
            }
        }
    }
}
