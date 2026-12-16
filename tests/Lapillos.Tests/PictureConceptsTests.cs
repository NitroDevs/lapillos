using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>Starting a Knowledge Journey from a Picture, with the scripted model or a fake one. Nothing goes online.</summary>
public class PictureConceptsTests
{
    /// <summary>The start of a PNG file, which is all the server looks at before the model does.</summary>
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];

    private static object Upload(byte[] bytes, string mediaType = "image/png") =>
        new { mediaType, data = Convert.ToBase64String(bytes) };

    [Fact]
    public async Task A_picture_starts_a_journey_at_the_Concept_the_model_names_and_its_cost_goes_with_that_Concept()
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Prices:Input", "1", "--Scripted:Prices:Output", "2");

        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "What is this?", picture = Upload(Png) });

        response.EnsureSuccessStatusCode();
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        var root = journey.GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("id").GetString() == journey.GetProperty("rootId").GetString());
        Assert.Equal(ScriptedLanguageModel.PictureConcept, root.GetProperty("name").GetString());
        var costs = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey.GetProperty("id").GetString()}/costs");
        var concept = Assert.Single(costs.GetProperty("concepts").EnumerateArray());
        Assert.Equal(journey.GetProperty("rootId").GetString(), concept.GetProperty("conceptId").GetString());
        Assert.Equal(1, concept.GetProperty("cost").GetProperty("calls").GetInt32());
        var began = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey.GetProperty("id").GetString()}/overview"))
            .GetProperty("setup").GetProperty("began");
        Assert.Equal(("home", "picture"), (began.GetProperty("way").GetString(), began.GetProperty("from").GetString()));
    }

    [Theory]
    [InlineData("image/png", false)]
    [InlineData("image/jpeg", true)]
    [InlineData("image/svg+xml", true)]
    public async Task Only_a_picture_that_is_what_it_says_it_is_is_looked_at(string mediaType, bool sayWrong)
    {
        await using var app = await RunningApp.StartAsync();
        byte[] bytes = sayWrong ? Png : [.. "not a picture"u8];

        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { picture = Upload(bytes, mediaType) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_picture_too_big_or_a_question_too_long_is_turned_away()
    {
        await using var app = await RunningApp.StartAsync();
        byte[] big = new byte[PictureConcepts.MaxBytes + 1];
        Png.CopyTo(big, 0);

        var tooBig = await app.Client.PostAsJsonAsync("/api/journeys", new { picture = Upload(big) });
        var tooLong = await app.Client.PostAsJsonAsync(
            "/api/journeys", new { concept = new string('a', PictureConcepts.MaxQuestion + 1), picture = Upload(Png) });

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (tooBig.StatusCode, tooLong.StatusCode));
    }

    [Fact]
    public async Task Naming_a_picture_counts_against_the_writing_limit_and_typing_a_name_does_not()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");

        var first = await app.Client.PostAsJsonAsync("/api/journeys", new { picture = Upload(Png) });
        var second = await app.Client.PostAsJsonAsync("/api/journeys", new { picture = Upload(Png) });
        var typed = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" });

        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.OK),
            (first.StatusCode, second.StatusCode, typed.StatusCode));
    }

    [Fact]
    public async Task The_model_is_sent_the_picture_and_the_readers_question()
    {
        var model = new Looking("""{"name":"Common sunflower"}""");
        var picture = new Picture(Png, "image/png");

        string? name = await PictureConcepts.NameAsync(model, picture, "What flower is this?", CancellationToken.None);

        Assert.Equal("Common sunflower", name);
        Assert.Same(picture, model.Picture);
        Assert.Contains("What flower is this?", model.Input);
    }

    [Theory]
    [InlineData("""{"name":""}""")]
    [InlineData("""{"name":"   "}""")]
    [InlineData("""{"other":"x"}""")]
    public async Task A_picture_the_model_cant_name_names_nothing(string answer) => Assert.Null(await PictureConcepts.NameAsync(new Looking(answer), new Picture(Png, "image/png"), null, CancellationToken.None));

    [Fact]
    public async Task A_model_that_cant_look_at_pictures_says_so()
    {
        var e = await Assert.ThrowsAsync<LanguageModelException>(() =>
            PictureConcepts.NameAsync(new ConceptGeneratorTests.FakeModel(), new Picture(Png, "image/png"), null, CancellationToken.None));

        Assert.Contains("can't look at pictures", e.Message);
    }

    [Theory]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })]
    [InlineData("image/gif", new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 })]
    [InlineData("image/webp", new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50 })]
    [InlineData("IMAGE/PNG", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })]
    public void Each_kind_every_provider_reads_is_taken(string mediaType, byte[] bytes)
    {
        var picture = PictureConcepts.Read(new PictureUpload(mediaType, Convert.ToBase64String(bytes)));

        Assert.Equal(mediaType.ToLowerInvariant(), picture?.MediaType);
    }

    /// <summary>A model that can look at pictures, and keeps what it was sent.</summary>
    private class Looking(string answer) : ILanguageModel
    {
        public string Name => "looking";

        public string? Input { get; private set; }

        public Picture? Picture { get; private set; }

        public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct)
        {
            (Input, Picture) = (input, picture);
            return Task.FromResult(answer);
        }
    }
}
