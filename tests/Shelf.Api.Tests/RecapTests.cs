using Microsoft.Extensions.Configuration;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shelf.Api.Books;
using Shelf.Api.Data;

namespace Shelf.Api.Tests;

public sealed class RecapTests(ShelfApiFactory factory) : IClassFixture<ShelfApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static readonly string Fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "e2e", "fixtures"));

    [Theory]
    [InlineData("Introduction by Someone", "", true)]
    [InlineData("Vorwort", "", true)]
    [InlineData("I", "<body class=\"x\" epub:type=\"frontmatter introduction\">", true)]
    [InlineData("Prologue", "<body>", false)]
    [InlineData("Prólogo", "<body>", false)]
    [InlineData("Introductions Are Made", "<body>", false)]
    [InlineData("Chapter 1", "<p>The introduction went badly.</p>", false)]
    public void An_introduction_is_told_from_the_story(string title, string html, bool about) => Assert.Equal(about, Recaps.IsAboutTheBook(title, html));

    [Fact]
    public async Task A_recap_leaves_out_the_introduction_and_the_passage_of_a_recording_still_being_heard()
    {
        var reader = await factory.SignUpAsync("Careful Recap Reader");
        var book = (await (await reader.PostAsJsonAsync("/books", new CreateBookRequest("The Careful One", "Someone", BookStatus.Reading, null), JsonOptions)).Content.ReadFromJsonAsync<BookResponse>(JsonOptions))!;
        var long1 = string.Join(' ', Enumerable.Repeat("The butler did it, as the ending shows.", 10));
        var long2 = string.Join(' ', Enumerable.Repeat("It rained on the old house all night.", 10));
        using (var content = new MultipartFormDataContent { { new ByteArrayContent(Epub(("Introduction", long1), ("Chapter One", long2), ("Chapter Two", "Morning came."))), "file", "careful.epub" } })
        {
            (await reader.PostAsync($"/books/{book.Id}/ebook", content)).EnsureSuccessStatusCode();
        }

        factory.Writer.Asked.Clear();
        (await reader.PostAsJsonAsync($"/books/{book.Id}/recap", new RecapRequest(2, 0.5), JsonOptions)).EnsureSuccessStatusCode();
        Assert.Contains(factory.Writer.Asked, ask => ask.Prompt.Contains("rained on the old house", StringComparison.Ordinal));
        Assert.DoesNotContain(factory.Writer.Asked, ask => ask.Prompt.Contains("butler", StringComparison.Ordinal));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ShelfDb>();
            var stored = await db.Books.IgnoreQueryFilters().SingleAsync(item => item.Id == book.Id);
            stored.AudioStoredName = "careful-audio";
            foreach (var (start, text) in new[] { (0.0, "Heard whole."), (15.0, "Still being said."), (30.0, "Not begun.") })
            {
                db.SpokenTexts.Add(new SpokenText { BookId = book.Id, AudioStoredName = "careful-audio", Start = start, Text = text });
            }

            await db.SaveChangesAsync();
        }

        factory.Writer.Asked.Clear();
        (await reader.PostAsJsonAsync($"/books/{book.Id}/recap", new RecapRequest(Seconds: 20), JsonOptions)).EnsureSuccessStatusCode();
        var asked = Assert.Single(factory.Writer.Asked).Prompt;
        Assert.Contains("Heard whole.", asked, StringComparison.Ordinal);
        Assert.DoesNotContain("Still being said.", asked, StringComparison.Ordinal);
    }

    private static byte[] Epub(params (string Title, string Text)[] chapters)
    {
        using var file = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void Write(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }

            Write("META-INF/container.xml", "<container xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles><rootfile full-path=\"c.opf\"/></rootfiles></container>");
            Write("c.opf", "<package xmlns=\"http://www.idpf.org/2007/opf\"><manifest>" + string.Concat(chapters.Select((_, at) => $"<item id=\"c{at}\" href=\"c{at}.xhtml\" media-type=\"application/xhtml+xml\"/>"))
                + "</manifest><spine>" + string.Concat(chapters.Select((_, at) => $"<itemref idref=\"c{at}\"/>")) + "</spine></package>");
            for (var at = 0; at < chapters.Length; at++)
            {
                Write($"c{at}.xhtml", $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><body><h1>{chapters[at].Title}</h1><p>{chapters[at].Text}</p></body></html>");
            }
        }

        return file.ToArray();
    }

    [Fact]
    public async Task A_recap_covers_the_book_up_to_the_place_and_nothing_after()
    {
        var reader = await factory.SignUpAsync("Recap Reader");
        var book = (await (await reader.PostAsJsonAsync("/books", new CreateBookRequest("Moby-Dick", "Herman Melville", BookStatus.Reading, null), JsonOptions)).Content.ReadFromJsonAsync<BookResponse>(JsonOptions))!;
        using (var content = new MultipartFormDataContent { { new StreamContent(File.OpenRead(Path.Combine(Fixtures, "moby.epub"))), "file", "moby.epub" } })
        {
            (await reader.PostAsync($"/books/{book.Id}/ebook", content)).EnsureSuccessStatusCode();
        }

        var epub = Path.Combine(Path.GetTempPath(), $"shelf-recap-{Guid.NewGuid():N}.epub");
        File.Copy(Path.Combine(Fixtures, "moby.epub"), epub);
        var chapters = Enumerable.Range(0, EpubFile.Chapters(epub)!.Count).Select(index => Search.PlainText(EpubFile.ChapterHtml(epub, index, "")!)).ToList();
        File.Delete(epub);
        var last = chapters.FindLastIndex(text => text.Length >= 200);
        var before = chapters.FindIndex(text => text.Length >= 200);
        Assert.True(last > before, "The fixture needs two chapters with text.");

        factory.Writer.Asked.Clear();
        var recap = await (await reader.PostAsJsonAsync($"/books/{book.Id}/recap", new RecapRequest(last, 0.5), JsonOptions)).Content.ReadFromJsonAsync<Recap>(JsonOptions);
        Assert.Equal(("The story so far.", last + 1, true), (recap!.Text, recap.Parts, recap.Partly));

        // Each earlier part is summed up from its own text; the recap sees the summaries and the latest passage read.
        var asked = factory.Writer.Asked.ToList();
        Assert.Contains(asked, ask => ask.Prompt.Contains(chapters[before][..100], StringComparison.Ordinal));
        var final = asked.Last().Prompt;
        Assert.Contains($"Part {before + 1}: Summary of a part.", final, StringComparison.Ordinal);
        var reached = chapters[last][..(chapters[last].Length / 2)];
        Assert.Contains(reached[^40..], final, StringComparison.Ordinal);
        // Nothing after the place goes anywhere.
        var after = chapters[last][(chapters[last].Length / 2 + 20)..];
        Assert.DoesNotContain(asked, ask => ask.Prompt.Contains(after[^40..], StringComparison.Ordinal));

        // Asked again, the summaries are kept: only the recap is written.
        var count = factory.Writer.Asked.Count;
        await reader.PostAsJsonAsync($"/books/{book.Id}/recap", new RecapRequest(last, 0.5), JsonOptions);
        Assert.Equal(count + 1, factory.Writer.Asked.Count);

        var stranger = await factory.SignUpAsync("Recap Stranger");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync($"/books/{book.Id}/recap", new RecapRequest(0, 0.5), JsonOptions)).StatusCode);
    }

    [Fact]
    public async Task The_writer_asks_anthropics_messages_api_with_the_key()
    {
        HttpRequestMessage? sent = null;
        string? body = null;
        var handler = new Answers(async request =>
        {
            (sent, body) = (request, await request.Content!.ReadAsStringAsync());
            return """{"content":[{"type":"text","text":"Ishmael went to sea."}]}""";
        });
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Recap:ApiKey"] = "sk-test" }).Build();
        var text = await new AnthropicWriter(new HttpClient(handler), configuration).WriteAsync("system", "prompt", 300, CancellationToken.None);
        Assert.Equal("Ishmael went to sea.", text);
        Assert.Equal(("https://api.anthropic.com/v1/messages", "sk-test", "2023-06-01"), (sent!.RequestUri!.AbsoluteUri, sent.Headers.GetValues("x-api-key").Single(), sent.Headers.GetValues("anthropic-version").Single()));
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(("claude-haiku-5-5", 300, "prompt"), (json.RootElement.GetProperty("model").GetString(), json.RootElement.GetProperty("max_tokens").GetInt32(), json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()));
    }

    private sealed class Answers(Func<HttpRequestMessage, Task<string>> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            new(HttpStatusCode.OK) { Content = new StringContent(await answer(request), System.Text.Encoding.UTF8, "application/json") };
    }
}

// A model that sums up each part the same way, and writes the same recap.
public sealed class StubRecapWriter : IRecapWriter
{
    public bool Ready => true;

    public ConcurrentQueue<(string System, string Prompt)> Asked { get; } = new();

    public Task<string?> WriteAsync(string system, string prompt, int most, CancellationToken cancellationToken)
    {
        Asked.Enqueue((system, prompt));
        return Task.FromResult<string?>(system.Contains("previously", StringComparison.Ordinal) ? "The story so far." : "Summary of a part.");
    }
}
