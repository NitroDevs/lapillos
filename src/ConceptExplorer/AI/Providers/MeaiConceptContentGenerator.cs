using System.Text.Json;
using System.Text.Json.Serialization;
using ConceptExplorer.AI.Models;
using ConceptExplorer.Domain;
using Microsoft.Extensions.AI;

namespace ConceptExplorer.AI.Providers;

// Shared implementation for all three providers — differences are only in which IChatClient is constructed.
public class MeaiConceptContentGenerator(IChatClient chatClient) : IConceptContentGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<GeneratedConceptContent> GenerateContentAsync(
        string conceptName,
        string? parentConceptName,
        CancellationToken ct = default)
    {
        var context = parentConceptName is not null
            ? $" (being explored in the context of \"{parentConceptName}\")"
            : string.Empty;

        var prompt = $$"""
            Generate educational content about "{{conceptName}}"{{context}}.
            Respond ONLY with valid JSON matching this exact schema:
            {
              "content": "<markdown text explaining the concept, 3-5 paragraphs>",
              "relatedTopics": ["<topic1>", "<topic2>", "<topic3>", "<topic4>"],
              "assets": [
                { "type": "Image|Audio|Video|PDF", "url": "<url>", "reason": "<why included>" }
              ],
              "sources": [
                { "type": "Url|Model", "value": "<url or 'model'>" }
              ]
            }
            Include exactly 4 related topics. Assets may be an empty array if none apply.
            Mark AI-generated information with source type "Model" and value "model".
            """;

        var response = await chatClient.GetResponseAsync(prompt, cancellationToken: ct);
        return ParseContent(response.Text);
    }

    public async Task<IReadOnlyList<string>> SuggestRelatedTopicsAsync(
        string conceptName,
        string content,
        int count,
        CancellationToken ct = default)
    {
        var prompt = $$"""
            Based on this content about "{{conceptName}}":
            {{content}}

            Suggest {{count}} additional related topics NOT already covered in the content above.
            Respond ONLY with valid JSON: { "topics": ["<topic1>", "<topic2>", ...] }
            """;

        var response = await chatClient.GetResponseAsync(prompt, cancellationToken: ct);
        var result = JsonSerializer.Deserialize<TopicsResponse>(ExtractJson(response.Text), JsonOptions);
        return result?.Topics ?? [];
    }

    public async Task<string> ExpandContentAsync(
        string conceptName,
        string existingContent,
        CancellationToken ct = default)
    {
        var prompt = $"""
            The following is existing content about "{conceptName}":
            {existingContent}

            Add 2-3 more paragraphs that expand on this topic with additional depth and detail.
            Respond ONLY with the additional markdown paragraphs (no JSON, no preamble).
            """;

        var response = await chatClient.GetResponseAsync(prompt, cancellationToken: ct);
        return response.Text;
    }

    private static GeneratedConceptContent ParseContent(string rawResponse)
    {
        var json = ExtractJson(rawResponse);
        var dto = JsonSerializer.Deserialize<ContentDto>(json, JsonOptions)
            ?? throw new InvalidOperationException("Failed to parse AI response.");

        var assets = (dto.Assets ?? []).Select(a => new AssetSuggestion(a.Type, a.Url, a.Reason)).ToList();
        var sources = (dto.Sources ?? []).Select(s => new Source(s.Type, s.Value)).ToList();

        return new GeneratedConceptContent(
            dto.Content ?? string.Empty,
            dto.RelatedTopics ?? [],
            assets,
            sources);
    }

    private static string ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : text;
    }

    private record ContentDto(
        [property: JsonPropertyName("content")] string? Content,
        [property: JsonPropertyName("relatedTopics")] List<string>? RelatedTopics,
        [property: JsonPropertyName("assets")] List<AssetDto>? Assets,
        [property: JsonPropertyName("sources")] List<SourceDto>? Sources);

    private record AssetDto(
        [property: JsonPropertyName("type")] AssetType Type,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("reason")] string Reason);

    private record SourceDto(
        [property: JsonPropertyName("type")] SourceType Type,
        [property: JsonPropertyName("value")] string Value);

    private record TopicsResponse(
        [property: JsonPropertyName("topics")] List<string>? Topics);
}
