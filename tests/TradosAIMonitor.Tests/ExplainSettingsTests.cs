using TradosAIMonitor.Data;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class ExplainSettingsTests
    {
        // As version 1.3.2 stored it
        private const string EarlierPrompt = @"You are analysing an OpenAI API call to explain token usage and cost.

Model: {model}
Prompt Tokens (uncached): {promptTokens}
Cached Tokens: {cachedTokens}
Completion Tokens: {completionTokens}
Total Tokens: {totalTokens}

Pricing rates (per million tokens):
- Input: ${inputRate}
- Cached Input: ${cachedRate}
- Output: ${outputRate}

Request excerpt (first 500 chars): {requestExcerpt}
Response excerpt (first 500 chars): {responseExcerpt}

Explain clearly and concisely:
1. Why each token count is what it is (consider system prompts, user message, formatting, etc.)
2. The detailed cost calculation breakdown showing the maths
3. Any factors affecting the counts
4. Why cached tokens may be zero (e.g., first call in conversation, cache miss, different conversation context, or no cacheable content)


Keep the explanation practical and to the point and DO NOT offer further assistance as this is not a chat feature.";

        private static AppSettingsData Upgrade(TemporaryDatabase file, string prompt)
        {
            file.Open();
            file.Execute($@"
                DROP TABLE ExplainAccounts;
                DROP TABLE AppSettings;
                CREATE TABLE AppSettings (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1), OpenAIApiKey TEXT, SelectedModel TEXT, ExplanationPrompt TEXT,
                    DefaultPricingVersion TEXT, ProxyBypassList TEXT);
                INSERT INTO AppSettings VALUES (1, 'test-key', 'gpt-4o', '{prompt.Replace("'", "''")}', '2026-01-02', 'my.host');");

            return file.Open().GetAppSettings();
        }

        [Theory]
        [InlineData(EarlierPrompt, true)]
        [InlineData(EarlierPrompt + "\n", true)]
        [InlineData(EarlierPrompt + " Answer in German.", false)]
        [InlineData("", false)]
        public void An_earlier_database_keeps_the_key_the_model_and_an_edited_prompt(string prompt, bool isReplaced)
        {
            using var file = new TemporaryDatabase();

            var settings = Upgrade(file, prompt);

            Assert.Equal((Provider.OpenAI.Id, new ExplainAccount("test-key", "gpt-4o"), "my.host"), (settings.ExplainProviderId, settings.ExplainAccount, settings.ProxyBypassList));
            Assert.Equal(isReplaced ? ExplainPrompt.Default : prompt, settings.ExplanationPrompt);
            Assert.False(file.Holds("test-key"));
            // The second start changes nothing
            Assert.Equal(settings.ExplainAccount, file.Open().GetAppSettings().ExplainAccount);
        }

        [Fact]
        public void The_line_ends_do_not_make_the_earlier_prompt_an_edited_one()
        {
            var unix = EarlierPrompt.Replace("\r\n", "\n");

            Assert.True(ExplainPrompt.IsEarlierDefault(unix));
            Assert.True(ExplainPrompt.IsEarlierDefault(unix.Replace("\n", "\r\n")));
            Assert.False(ExplainPrompt.IsEarlierDefault(ExplainPrompt.Default));
        }

        [Fact]
        public void Each_provider_keeps_its_own_key_and_model()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            var settings = database.GetAppSettings();
            Assert.Equal((Provider.OpenAI.Id, new ExplainAccount("", ""), ExplainPrompt.Default), (settings.ExplainProviderId, settings.ExplainAccount, settings.ExplanationPrompt));

            settings.ExplainAccount = new ExplainAccount("key-1", "model-1");
            settings.ExplainProviderId = Provider.Gemini.Id;
            settings.ExplainAccount = new ExplainAccount("key-2", "model-2");
            database.SaveAppSettings(settings);

            settings = file.Open().GetAppSettings();
            Assert.Equal((Provider.Gemini.Id, new ExplainAccount("key-2", "model-2")), (settings.ExplainProviderId, settings.ExplainAccount));
            settings.ExplainProviderId = Provider.OpenAI.Id;
            Assert.Equal(new ExplainAccount("key-1", "model-1"), settings.ExplainAccount);
        }

        [Fact]
        public void Saving_the_settings_does_not_add_the_installed_prices_again()
        {
            using var file = new TemporaryDatabase();
            var database = file.Open();
            database.SaveAppSettings(database.GetAppSettings());
            file.Execute("DELETE FROM PriceList WHERE ApiModelId = 'gpt-4o'");

            Assert.Null(file.Open().GetPrices().Find(Provider.OpenAI.Id, "gpt-4o"));
        }
    }
}
