using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;

namespace Lapillos.Tests;

/// <summary>A file written into an agent's answer as it is sent, in place of its marker.</summary>
public class AnswerFileTests
{
    /// <summary>Everything a JSON string must escape, among text that it needn't, and longer than what is written at once.</summary>
    private static readonly string File =
        "{\n  \"name\": \"Žižkov \\\\ 🌋\",\r\n\t\"data\": \"" + new string('+', 100_000) + "\"\u0001\u001f\u007f}\n";

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(45)]
    [InlineData(100_000)]
    public async Task The_file_stands_where_its_marker_was_however_the_answer_is_cut_up(int piece)
    {
        var sent = new MemoryStream();
        var http = new DefaultHttpContext();
        http.Response.Body = sent;
        AnswerFile.Use(http);
        string marker = AnswerFile.Of(http, async (to, ct) =>
        {
            foreach (byte[] part in Encoding.UTF8.GetBytes(File).Chunk(33_333))
            {
                await to.WriteAsync(part, ct);
            }
        });
        // Words like the marker's own before it and after it stay as they are.
        byte[] answer = Encoding.UTF8.GetBytes(
            "data: " + JsonSerializer.Serialize(new { first = "lapillos-file-lapillos-file-", text = marker, last = "lapillos-file-" }) + "\n\n");

        foreach (byte[] part in answer.Chunk(piece))
        {
            await http.Response.Body.WriteAsync(part);
        }

        await http.Response.Body.FlushAsync();
        string got = Encoding.UTF8.GetString(sent.ToArray());
        Assert.StartsWith("data: ", got, StringComparison.Ordinal);
        Assert.EndsWith("\n\n", got, StringComparison.Ordinal);
        // One line, as an event's data must be.
        Assert.Equal(got.Length - 2, got.IndexOf('\n', StringComparison.Ordinal));
        var read = JsonSerializer.Deserialize<JsonElement>(got["data: ".Length..]);
        Assert.Equal(
            ("lapillos-file-lapillos-file-", File, "lapillos-file-"),
            (read.GetProperty("first").GetString(), read.GetProperty("text").GetString(), read.GetProperty("last").GetString()));
    }

    [Fact]
    public async Task An_answer_without_a_file_goes_as_it_is()
    {
        var sent = new MemoryStream();
        var http = new DefaultHttpContext();
        http.Response.Body = sent;
        AnswerFile.Use(http);

        await http.Response.WriteAsync("lapillos-file-");

        Assert.Equal("lapillos-file-", Encoding.UTF8.GetString(sent.ToArray()));
    }
}
