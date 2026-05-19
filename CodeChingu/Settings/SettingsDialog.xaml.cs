using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CodeChingu.Actions;
using CodeChingu.Providers;
using CodeChingu.Services;
using Microsoft.VisualStudio.PlatformUI;

#pragma warning disable VSTHRD100

namespace CodeChingu.Settings
{
    /// <summary>
    /// Modal dialog for first-run and missing-settings configuration.
    /// </summary>
    public partial class SettingsDialog : DialogWindow
    {
        private readonly LocalSettingsStore settingsStore;
        private bool suppressProviderSelectionChanged;
        private bool suppressSettingsEvents;
        private bool isAutoLoadingModels;

        public SettingsDialog(LocalSettingsStore settingsStore, string description = null)
        {
            InitializeComponent();

            this.settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));

            ProviderComboBox.ItemsSource = ProviderCatalog.Definitions;
            ProviderComboBox.DisplayMemberPath = nameof(ProviderDefinition.DisplayName);
            ProviderComboBox.SelectedValuePath = nameof(ProviderDefinition.Kind);

            if (!string.IsNullOrWhiteSpace(description))
            {
                DescriptionTextBlock.Text = description;
            }
        }

        public ProviderSettings SavedSettings { get; private set; }

        private async void SettingsDialog_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await LoadSettingsIntoUiAsync();
            }
            catch (Exception ex)
            {
                UpdateStatus($"Failed to load settings: {ex.Message}");
            }
        }

        private async void ProviderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (suppressProviderSelectionChanged || suppressSettingsEvents)
            {
                return;
            }

            var provider = GetSelectedProvider();
            var definition = ProviderCatalog.GetDefinition(provider);
            var settings = await settingsStore.LoadAsync();
            var savedModel = settings.GetSavedModel(provider);

            BaseUrlTextBox.Text = definition.DefaultBaseUrl;
            ApiKeyPasswordBox.Password = settings.GetSavedApiKey(provider);
            RefreshModelDisplay(provider, string.IsNullOrWhiteSpace(savedModel) ? definition.DefaultModel : savedModel);

            if (!ProviderRequiresApiKey(provider) || !string.IsNullOrWhiteSpace(ApiKeyPasswordBox.Password))
            {
                await AutoLoadModelsForCurrentProviderAsync();
            }
        }

        private void ApiKeyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (suppressSettingsEvents)
            {
                return;
            }

            var provider = GetSelectedProvider();
            var currentModel = ModelComboBox.Text;
            var definition = ProviderCatalog.GetDefinition(provider);
            RefreshModelDisplay(provider, string.IsNullOrWhiteSpace(currentModel) ? definition.DefaultModel : currentModel);
        }

        private async void LoadModelsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = await BuildSettingsFromUiAsync();
                if (settings.RequiresApiKey && string.IsNullOrWhiteSpace(settings.ApiKey))
                {
                    MessageBox.Show(
                        "Please enter an API key before loading models for this provider.",
                        "API Key Required",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                await LoadModelsForSettingsAsync(settings);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error loading models: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void TestProviderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = await BuildSettingsFromUiAsync();
                if (!settings.IsValid)
                {
                    MessageBox.Show(
                        "Please provide a valid provider, model, base URL, and API key when required before testing.",
                        "Settings Required",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    FocusPrimaryInput(settings.Provider);
                    return;
                }

                ToggleBusyState(true);
                TestResultTextBox.Text = "Testing provider...";
                var result = await TestProviderCalls.TestProviderAsync(settings);
                TestResultTextBox.Text = result;
                UpdateStatus("Provider test completed.");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error testing provider: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                ToggleBusyState(false);
            }
        }

        private async void OkButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = await BuildSettingsFromUiAsync();
                if (!settings.IsValid)
                {
                    UpdateHint(settings.Provider);
                    MessageBox.Show(
                        "Please provide a valid provider, model, base URL, and API key when required.",
                        "Settings Required",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    FocusPrimaryInput(settings.Provider);
                    return;
                }

                await settingsStore.SaveAsync(settings);
                SavedSettings = settings;
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving settings: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private async Task LoadSettingsIntoUiAsync()
        {
            suppressProviderSelectionChanged = true;
            suppressSettingsEvents = true;

            try
            {
                var settings = await settingsStore.LoadAsync();
                ProviderComboBox.SelectedValue = settings.Provider;
                BaseUrlTextBox.Text = settings.BaseUrl;
                ApiKeyPasswordBox.Password = settings.ApiKey ?? string.Empty;
                CustomInstructionsTextBox.Text = settings.CustomInstructions ?? string.Empty;
                UseCurrentLocaleCheckBox.IsChecked = settings.UseCurrentLocale;
                AutoCodebaseContextCheckBox.IsChecked = settings.AutoCodebaseContextEnabled;
                var savedModel = settings.GetSavedModel(settings.Provider);
                RefreshModelDisplay(settings.Provider, string.IsNullOrWhiteSpace(savedModel) ? settings.Model : savedModel);
                UpdateHint(settings.Provider);
                UpdateStatus("Configure the provider and save to continue.");
                FocusPrimaryInput(settings.Provider);

                if (!ProviderRequiresApiKey(settings.Provider) || !string.IsNullOrWhiteSpace(ApiKeyPasswordBox.Password))
                {
                    await AutoLoadModelsForCurrentProviderAsync();
                }
            }
            finally
            {
                suppressSettingsEvents = false;
                suppressProviderSelectionChanged = false;
            }
        }

        private async Task<ProviderSettings> BuildSettingsFromUiAsync()
        {
            var settings = await settingsStore.LoadAsync();
            var provider = GetSelectedProvider();
            settings.Provider = provider;
            settings.BaseUrl = GetCurrentBaseUrl(provider);
            settings.ApiKey = ApiKeyPasswordBox.Password?.Trim() ?? string.Empty;
            settings.SetSavedApiKey(provider, settings.ApiKey);
            settings.Model = GetCurrentModel(provider);
            settings.SetSavedModel(provider, settings.Model);
            settings.CustomInstructions = CustomInstructionsTextBox.Text?.Trim() ?? string.Empty;
            settings.UseCurrentLocale = false;
            settings.AutoCodebaseContextEnabled = AutoCodebaseContextCheckBox.IsChecked ?? true;
            return settings;
        }

        private ProviderKind GetSelectedProvider()
        {
            if (ProviderComboBox.SelectedValue is ProviderKind selectedProvider)
            {
                return selectedProvider;
            }

            if (ProviderComboBox.SelectedItem is ProviderDefinition definition)
            {
                return definition.Kind;
            }

            return ProviderKind.OpenAI;
        }

        private string GetCurrentBaseUrl(ProviderKind provider)
        {
            var enteredValue = BaseUrlTextBox.Text?.Trim();
            return string.IsNullOrWhiteSpace(enteredValue)
                ? ProviderCatalog.GetDefinition(provider).DefaultBaseUrl
                : enteredValue;
        }

        private string GetCurrentModel(ProviderKind provider)
        {
            var enteredValue = ModelComboBox.Text?.Trim();
            if (ProviderRequiresApiKey(provider) && string.IsNullOrWhiteSpace(ApiKeyPasswordBox.Password))
            {
                return string.Empty;
            }

            return string.IsNullOrWhiteSpace(enteredValue)
                ? ProviderCatalog.GetDefinition(provider).DefaultModel
                : enteredValue;
        }

        private bool ProviderRequiresApiKey(ProviderKind provider)
        {
            return provider != ProviderKind.Ollama;
        }

        private bool CanShowModels(ProviderKind provider)
        {
            return !ProviderRequiresApiKey(provider) || !string.IsNullOrWhiteSpace(ApiKeyPasswordBox.Password);
        }

        private void RefreshModelDisplay(ProviderKind provider, string preferredModel)
        {
            var definition = ProviderCatalog.GetDefinition(provider);
            if (!CanShowModels(provider))
            {
                ModelComboBox.ItemsSource = Array.Empty<string>();
                ModelComboBox.Text = string.Empty;
                UpdateHint(provider);
                UpdateStatus($"{definition.DisplayName} requires an API key before any model can be shown.");
                return;
            }

            var modelToUse = string.IsNullOrWhiteSpace(preferredModel)
                ? definition.DefaultModel
                : preferredModel;

            UpdateModelOptions(provider, modelToUse);
            ModelComboBox.Text = modelToUse;
            UpdateHint(provider);
            UpdateStatus($"{definition.DisplayName} selected.");
        }

        private void UpdateModelOptions(
            ProviderKind provider,
            string currentModel,
            IReadOnlyList<string> loadedModels = null)
        {
            var definition = ProviderCatalog.GetDefinition(provider);
            var models = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddModel(string model)
            {
                if (!string.IsNullOrWhiteSpace(model) && seen.Add(model))
                {
                    models.Add(model);
                }
            }

            AddModel(currentModel);

            if (loadedModels != null)
            {
                foreach (var model in loadedModels)
                {
                    AddModel(model);
                }
            }

            foreach (var model in definition.SuggestedModels)
            {
                AddModel(model);
            }

            ModelComboBox.ItemsSource = models;

            if (!string.IsNullOrWhiteSpace(currentModel))
            {
                ModelComboBox.Text = currentModel;
            }
            else if (models.Count > 0)
            {
                ModelComboBox.Text = models[0];
            }
        }

        private void UpdateHint(ProviderKind provider)
        {
            HintTextBlock.Text = provider == ProviderKind.Ollama
                ? "Ollama uses a local endpoint and does not require an API key."
                : "For hosted providers, enter your API key before saving or loading models.";
        }

        private void UpdateStatus(string message)
        {
            StatusTextBlock.Text = message;
        }

        private void ToggleBusyState(bool isBusy)
        {
            LoadModelsButton.IsEnabled = !isBusy;
            TestProviderButton.IsEnabled = !isBusy;
            OkButton.IsEnabled = !isBusy;
            ProviderComboBox.IsEnabled = !isBusy;
            ModelComboBox.IsEnabled = !isBusy;
            BaseUrlTextBox.IsEnabled = !isBusy;
            ApiKeyPasswordBox.IsEnabled = !isBusy;
            CustomInstructionsTextBox.IsEnabled = !isBusy;
            // UseCurrentLocaleCheckBox.IsEnabled = !isBusy;

            if (isBusy)
            {
                UpdateStatus("Loading models...");
            }
        }

        private void FocusPrimaryInput(ProviderKind provider)
        {
            if (provider == ProviderKind.Ollama)
            {
                if (string.IsNullOrWhiteSpace(ModelComboBox.Text))
                {
                    ModelComboBox.Focus();
                }
                else
                {
                    BaseUrlTextBox.Focus();
                }

                return;
            }

            if (string.IsNullOrWhiteSpace(ApiKeyPasswordBox.Password))
            {
                ApiKeyPasswordBox.Focus();
                ApiKeyPasswordBox.SelectAll();
                return;
            }

            if (string.IsNullOrWhiteSpace(ModelComboBox.Text))
            {
                ModelComboBox.Focus();
                return;
            }

            ProviderComboBox.Focus();
        }

        private async Task AutoLoadModelsForCurrentProviderAsync()
        {
            if (isAutoLoadingModels)
            {
                return;
            }

            try
            {
                isAutoLoadingModels = true;
                var settings = await BuildSettingsFromUiAsync();
                if (settings.RequiresApiKey && string.IsNullOrWhiteSpace(settings.ApiKey))
                {
                    return;
                }

                await LoadModelsForSettingsAsync(settings);
            }
            catch (Exception ex)
            {
                UpdateStatus($"Failed to auto-load models: {ex.Message}");
            }
            finally
            {
                isAutoLoadingModels = false;
            }
        }

        private async Task LoadModelsForSettingsAsync(ProviderSettings settings)
        {
            ToggleBusyState(true);

            try
            {
                var provider = ProviderFactory.CreateProvider(settings);
                var models = await provider.GetAvailableModelsAsync();

                if (models == null || models.Count == 0)
                {
                    UpdateStatus("No models were returned by the provider.");
                    return;
                }

                UpdateModelOptions(settings.Provider, settings.Model, models);
                if (models.Any(model => string.Equals(model, settings.Model, StringComparison.OrdinalIgnoreCase)))
                {
                    ModelComboBox.Text = settings.Model;
                }
                else
                {
                    ModelComboBox.Text = models[0];
                }

                UpdateStatus($"{models.Count} models loaded from {ProviderCatalog.GetDefinition(settings.Provider).DisplayName}.");
            }
            finally
            {
                ToggleBusyState(false);
            }
        }
    }
}
