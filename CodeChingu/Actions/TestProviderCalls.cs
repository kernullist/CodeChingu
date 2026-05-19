using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CodeChingu.Providers;

namespace CodeChingu.Actions
{
    /// <summary>
    /// Provides a simple test method for calling the configured provider to verify API connections.
    /// </summary>
    public static class TestProviderCalls
    {
        /// <summary>
        /// Tests the configured provider by sending a simple prompt and returning a sample response.
        /// </summary>
        /// <param name="settings">Provider settings to use for the test call</param>
        /// <returns>A sample response string from the provider or an error message</returns>
        public static async Task<string> TestProviderAsync(ProviderSettings settings)
        {
            if (settings == null)
                return "Error: Provider settings are null";

            try
            {
                var provider = ProviderFactory.CreateProvider(settings);
                
                // Create a simple test message
                var messages = new List<ChatMessage>
                {
                    new ChatMessage
                    {
                        Role = "user",
                        Content = "Hello! Please respond with 'Test successful' to confirm that the provider is working correctly."
                    }
                };
                
                // Make a call to the provider - this will throw an exception if there's a configuration issue
                var response = await provider.SendChatCompletionAsync(messages, temperature: 0);
                
                if (response.Success)
                {
                    // Return a success message along with the first few characters of response
                    string responseText = response.Content ?? "No content";
                    return $"Test successful! First 100 chars of response: {responseText.Substring(0, Math.Min(100, responseText.Length))}";
                }
                else
                {
                    return $"Test failed with error: {response.ErrorMessage}";
                }
            }
            catch (Exception ex)
            {
                return $"Test failed with exception: {ex.Message}";
            }
        }
    }
}
