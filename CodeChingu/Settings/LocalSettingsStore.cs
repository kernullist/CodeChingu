using System;
using System.IO;
using System.Threading.Tasks;
using CodeChingu.Providers;
using Newtonsoft.Json;

namespace CodeChingu.Settings
{
    /// <summary>
    /// Stores provider settings under %LOCALAPPDATA%\.codechingu.
    /// </summary>
    public sealed class LocalSettingsStore
    {
        private const string SettingsDirectoryName = ".codechingu";
        private const string SettingsFileName = "settings.json";

        public string SettingsDirectoryPath =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                SettingsDirectoryName);

        public string SettingsFilePath => Path.Combine(SettingsDirectoryPath, SettingsFileName);
        public bool HasSavedSettingsFile => File.Exists(SettingsFilePath);

        public Task<ProviderSettings> LoadAsync()
        {
            return Task.FromResult(Load());
        }

        public ProviderSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsFilePath))
                {
                    return Normalize(new ProviderSettings());
                }

                var json = File.ReadAllText(SettingsFilePath);
                var settings = JsonConvert.DeserializeObject<ProviderSettings>(json);
                return Normalize(settings);
            }
            catch
            {
                return Normalize(new ProviderSettings());
            }
        }

        public Task SaveAsync(ProviderSettings settings)
        {
            Save(settings);
            return Task.CompletedTask;
        }

        public void Save(ProviderSettings settings)
        {
            var normalized = Normalize(settings);
            Directory.CreateDirectory(SettingsDirectoryPath);
            var json = JsonConvert.SerializeObject(normalized, Formatting.Indented);
            File.WriteAllText(SettingsFilePath, json);
        }

        private static ProviderSettings Normalize(ProviderSettings settings)
        {
            settings ??= new ProviderSettings();

            if (!Enum.IsDefined(typeof(ProviderKind), settings.Provider))
            {
                settings.Provider = ProviderKind.OpenAI;
            }

            var definition = ProviderCatalog.GetDefinition(settings.Provider);

            if (string.IsNullOrWhiteSpace(settings.BaseUrl))
            {
                settings.BaseUrl = definition.DefaultBaseUrl;
            }

            if (string.IsNullOrWhiteSpace(settings.Model))
            {
                settings.Model = definition.DefaultModel;
            }

            if (settings.ApiKey == null)
            {
                settings.ApiKey = string.Empty;
            }

            if (settings.CustomInstructions == null)
            {
                settings.CustomInstructions = string.Empty;
            }

            settings.ProviderApiKeys ??= new System.Collections.Generic.Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(settings.ApiKey) && string.IsNullOrWhiteSpace(settings.GetSavedApiKey(settings.Provider)))
            {
                settings.SetSavedApiKey(settings.Provider, settings.ApiKey);
            }

            settings.ApiKey = settings.GetSavedApiKey(settings.Provider);

            settings.ProviderModels ??= new System.Collections.Generic.Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(settings.Model) && string.IsNullOrWhiteSpace(settings.GetSavedModel(settings.Provider)))
            {
                settings.SetSavedModel(settings.Provider, settings.Model);
            }

            settings.Model = settings.GetSavedModel(settings.Provider) is string savedModel && !string.IsNullOrWhiteSpace(savedModel)
                ? savedModel
                : settings.Model;

            if (settings.Temperature < 0f)
            {
                settings.Temperature = 0f;
            }
            else if (settings.Temperature > 2f)
            {
                settings.Temperature = 2f;
            }

            if (settings.UseCurrentLocale == default)
            {
                settings.UseCurrentLocale = true;
            }

            if (settings.AutoCodebaseContextEnabled == default)
            {
                settings.AutoCodebaseContextEnabled = true;
            }

            return settings;
        }
    }
}
