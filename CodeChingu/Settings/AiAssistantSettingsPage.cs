using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;

// Disable CS3021 warning: CLSCompliant attribute not needed when assembly doesn't have it
#pragma warning disable CS3021

namespace CodeChingu.Settings
{
    /// <summary>
    /// Visual Studio Options page for AI Assistant settings.
    /// </summary>
    [ClassInterface(ClassInterfaceType.AutoDual)]
    [CLSCompliant(false), ComVisible(true)]
    [Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890")]
    public class AiAssistantSettingsPage : DialogPage
    {
        private Providers.ProviderKind provider = Providers.ProviderKind.OpenAI;
        private string baseUrl = "https://api.openai.com/v1";
        private string apiKey = "";
        private string model = "gpt-4.1-mini";
        private float temperature = 0.7f;
        private int? maxTokens = null;
        private string customInstructions = "";

        /// <summary>
        /// Gets or sets the selected provider.
        /// </summary>
        [Category("AI Assistant")]
        [DisplayName("Provider")]
        [Description("The LLM provider to use for requests.")]
        public Providers.ProviderKind Provider
        {
            get { return provider; }
            set { provider = value; }
        }

        /// <summary>
        /// Gets or sets the API base URL.
        /// </summary>
        [Category("AI Assistant")]
        [DisplayName("Base URL")]
        [Description("The base URL for the AI API endpoint (e.g., https://api.openai.com/v1)")]
        public string BaseUrl
        {
            get { return baseUrl; }
            set { baseUrl = value ?? "https://api.openai.com/v1"; }
        }

        /// <summary>
        /// Gets or sets the API key.
        /// </summary>
        [Category("AI Assistant")]
        [DisplayName("API Key")]
        [Description("Your API key for the AI provider")]
        public string ApiKey
        {
            get { return apiKey; }
            set { apiKey = value ?? string.Empty; }
        }

        /// <summary>
        /// Gets or sets the model name.
        /// </summary>
        [Category("AI Assistant")]
        [DisplayName("Model")]
        [Description("The model to use (e.g., gpt-4, gpt-3.5-turbo)")]
        public string Model
        {
            get { return model; }
            set { model = value ?? "gpt-4.1-mini"; }
        }

        /// <summary>
        /// Gets or sets the temperature (0-2).
        /// </summary>
        [Category("AI Assistant")]
        [DisplayName("Temperature")]
        [Description("Response creativity (0=focused, 2=creative). Default: 0.7")]
        public float Temperature
        {
            get { return temperature; }
            set { temperature = Math.Max(0, Math.Min(2, value)); }
        }

        /// <summary>
        /// Gets or sets the maximum tokens.
        /// </summary>
        [Category("AI Assistant")]
        [DisplayName("Max Tokens")]
        [Description("Maximum tokens in response (0 for model default)")]
        public int MaxTokens
        {
            get { return maxTokens ?? 0; }
            set { maxTokens = value > 0 ? (int?)value : null; }
        }

        /// <summary>
        /// Gets or sets additional instructions that are always sent to the LLM.
        /// </summary>
        [Category("AI Assistant")]
        [DisplayName("Custom Instructions")]
        [Description("Always include these instructions in the system prompt, for example coding style or response preferences.")]
        public string CustomInstructions
        {
            get { return customInstructions; }
            set { customInstructions = value ?? string.Empty; }
        }

        /// <summary>
        /// Gets the settings as a ProviderSettings object.
        /// </summary>
        public Providers.ProviderSettings ToProviderSettings()
        {
            return new Providers.ProviderSettings
            {
                Provider = this.Provider,
                BaseUrl = this.BaseUrl,
                ApiKey = this.ApiKey,
                Model = this.Model,
                Temperature = this.Temperature,
                MaxTokens = this.MaxTokens > 0 ? (int?)this.MaxTokens : null,
                CustomInstructions = this.CustomInstructions
            };
        }
    }
}
