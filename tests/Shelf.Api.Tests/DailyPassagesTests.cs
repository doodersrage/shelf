using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shelf.Api.Books;
using Shelf.Api.Data;
using Shelf.Api.Readers;

namespace Shelf.Api.Tests;

public sealed class DailyPassagesTests(ShelfApiFactory factory) : IClassFixture<ShelfApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static readonly DateTimeOffset LongAgo = DateTimeOffset.UtcNow.AddDays(-200);

    [Fact]
    public async Task A_few_come_round_each_day_the_same_all_day_and_choosing_brings_no_other_in_their_place()
    {
        var (client, id, db, scope) = await ReaderAsync("Passage Reader");
        await using var _ = scope;
        var books = await BooksAsync(client, 4);
        await QuotesAsync(db, books, 9, "Kept");
        Assert.Empty((await DailyPassages.TodayAsync(db)).Waiting);
        Assert.DoesNotContain("id=\"passages\"", await client.GetStringAsync("/"));
        db.Highlights.Add(new Highlight { BookId = books[0], ChapterIndex = 1, Text = "The tenth.", Note = "Mine.", NotedAt = LongAgo });
        await db.SaveChangesAsync();

        var first = await DailyPassages.TodayAsync(db);
        Assert.Equal((3, 0), (first.Waiting.Length, first.Chosen));
        Assert.Equal(3, first.Waiting.Select(item => item.BookId).Distinct().Count());
        Assert.Equal(first.Waiting, (await DailyPassages.TodayAsync(db)).Waiting);
        var home = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        Assert.All(first.Waiting, item => Assert.Contains(item.Text, home));

        // Chosen with Home's own form: that one goes, and the other two stay as they were.
        var gone = first.Waiting[0];
        await ShelfApiFactory.PostFormAsync(client, "/", "/books/passages/choose", new() { ["passage"] = Key(gone), ["choice"] = "keep" });
        db.ChangeTracker.Clear();
        var second = await DailyPassages.TodayAsync(db);
        Assert.Equal(first.Waiting[1..], second.Waiting);
        Assert.Equal(1, second.Chosen);
        Assert.Equal(db.Today.AddDays(DailyPassages.KeepDays), (await db.PassageReviews.SingleAsync()).NextOn);

        Assert.True(await DailyPassages.ChooseAsync(db, second.Waiting[0].Highlight, second.Waiting[0].Id, PassageChoice.Less));
        Assert.True(await DailyPassages.ChooseAsync(db, second.Waiting[1].Highlight, second.Waiting[1].Id, PassageChoice.Never));
        Assert.Equal((0, 3), ((await DailyPassages.TodayAsync(db)).Waiting.Length, (await DailyPassages.TodayAsync(db)).Chosen));
        Assert.Contains("That's all for today.", WebUtility.HtmlDecode(await client.GetStringAsync("/")));

        // Days on: none of the three until its day, then the one kept, and never the one told not to.
        await db.PassageReviews.ExecuteUpdateAsync(set => set.SetProperty(item => item.ReviewedOn, db.Today.AddDays(-1)));
        var seen = await DrawnAsync(db);
        Assert.DoesNotContain(seen, item => first.Waiting.Select(Key).Contains(Key(item)));
        await db.PassageReviews.Where(item => item.NextOn != null).ExecuteUpdateAsync(set => set.SetProperty(item => item.NextOn, db.Today));
        seen = await DrawnAsync(db);
        Assert.Contains(seen, item => Key(item) == Key(gone));
        Assert.DoesNotContain(seen, item => Key(item) == Key(second.Waiting[1]));

        // Unless it is let back.
        Assert.Equal(1, await DailyPassages.KeptOffAsync(db));
        Assert.Contains("Kept off Home: 1.", await client.GetStringAsync("/quotes"));
        Assert.Equal(1, await DailyPassages.BringBackAsync(db));
        Assert.Contains(await DrawnAsync(db), item => Key(item) == Key(second.Waiting[1]));
        Assert.Equal(id, db.ReaderId);
    }

    [Fact]
    public async Task Only_the_readers_own_rested_passages_come_and_no_one_else_can_choose_for_them()
    {
        var (client, ownerId, db, scope) = await ReaderAsync("Passage Owner");
        await using var _ = scope;
        var (friend, friendId, friendDb, friendScope) = await ReaderAsync("Passage Borrower");
        await using var __ = friendScope;
        var books = await BooksAsync(client, 3);
        await QuotesAsync(db, books, 12, "Owner's");
        // The borrower's own mark in the owner's book, one kept yesterday, and one in a book being read.
        db.Highlights.Add(new Highlight { BookId = books[0], ReaderId = friendId, ChapterIndex = 0, Text = "The borrower's own.", NotedAt = LongAgo });
        db.Quotes.Add(new Quote { BookId = books[0], Text = "Only yesterday.", NotedAt = DateTimeOffset.UtcNow.AddDays(-1) });
        var open = (await (await client.PostAsJsonAsync("/books", new CreateBookRequest("Still Open", "Someone", BookStatus.Reading, null), JsonOptions)).Content.ReadFromJsonAsync<BookResponse>(JsonOptions))!;
        db.Quotes.Add(new Quote { BookId = open.Id, Text = "In a book being read.", NotedAt = LongAgo });
        await db.SaveChangesAsync();
        (await client.PostAsJsonAsync($"/books/{books[0]}/lend", new LendRequest(friendId, null), JsonOptions)).EnsureSuccessStatusCode();

        var drawn = await DrawnAsync(db);
        Assert.Equal(12, drawn.Count);
        Assert.All(drawn, item => Assert.StartsWith("Owner's", item.Text));

        // The borrower has none of them, though the book is with them, and can't choose for one.
        Assert.Empty((await DailyPassages.TodayAsync(friendDb)).Waiting);
        Assert.False(await DailyPassages.ChooseAsync(friendDb, false, drawn[0].Id, PassageChoice.Never));
        await ShelfApiFactory.PostFormAsync(friend, "/", "/books/passages/choose", new() { ["passage"] = Key(drawn[0]), ["choice"] = "never" });
        Assert.Equal(0, await db.PassageReviews.IgnoreQueryFilters().CountAsync(item => item.QuoteId == drawn[0].Id));

        // A form without its token, from another site say, is refused; nonsense in one changes nothing.
        var forged = await client.PostAsync("/books/passages/choose", new FormUrlEncodedContent(new Dictionary<string, string> { ["passage"] = Key(drawn[0]), ["choice"] = "never" }));
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        foreach (var (passage, choice) in new[] { ("quote:x", "keep"), (Key(drawn[0]), "7"), ("", "") })
        {
            await ShelfApiFactory.PostFormAsync(client, "/", "/books/passages/choose", new() { ["passage"] = passage, ["choice"] = choice });
        }

        Assert.Equal(0, await db.PassageReviews.CountAsync());

        // A passage deleted takes its choice with it.
        Assert.True(await DailyPassages.ChooseAsync(db, false, drawn[0].Id, PassageChoice.Keep));
        await db.Quotes.Where(quote => quote.Id == drawn[0].Id).ExecuteDeleteAsync();
        Assert.Equal(0, await db.PassageReviews.IgnoreQueryFilters().CountAsync(item => item.ReaderId == ownerId));
    }

    private static string Key(DailyPassage item) => $"{(item.Highlight ? "highlight" : "quote")}:{item.Id}";

    // Everything that could come: today's few chosen away, and again, until none is left; then the choices put back.
    private static async Task<List<DailyPassage>> DrawnAsync(ShelfDb db)
    {
        var before = await db.PassageReviews.AsNoTracking().ToListAsync();
        var drawn = new List<DailyPassage>();
        while (await DailyPassages.TodayAsync(db) is { Waiting.Length: > 0 } today)
        {
            drawn.AddRange(today.Waiting);
            foreach (var item in today.Waiting)
            {
                await DailyPassages.ChooseAsync(db, item.Highlight, item.Id, PassageChoice.Less);
            }

            await db.PassageReviews.ExecuteUpdateAsync(set => set.SetProperty(item => item.ReviewedOn, db.Today.AddDays(-1)));
            db.ChangeTracker.Clear();
        }

        await db.PassageReviews.ExecuteDeleteAsync();
        db.ChangeTracker.Clear();
        db.PassageReviews.AddRange(before);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return drawn;
    }

    private async Task<(HttpClient Client, int Id, ShelfDb Db, AsyncServiceScope Scope)> ReaderAsync(string name)
    {
        var client = await factory.SignUpAsync(name);
        var id = await factory.ReaderIdAsync(name);
        var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ShelfReader>().Use(id);
        return (client, id, scope.ServiceProvider.GetRequiredService<ShelfDb>(), scope);
    }

    private static async Task<int[]> BooksAsync(HttpClient client, int count)
    {
        var ids = new List<int>();
        for (var n = 0; n < count; n++)
        {
            ids.Add((await (await client.PostAsJsonAsync("/books", new CreateBookRequest($"Finished {n}", "Someone", BookStatus.Finished, null), JsonOptions)).Content.ReadFromJsonAsync<BookResponse>(JsonOptions))!.Id);
        }

        return [.. ids];
    }

    private static async Task QuotesAsync(ShelfDb db, int[] books, int count, string words)
    {
        db.Quotes.AddRange(Enumerable.Range(0, count).Select(n => new Quote { BookId = books[n % books.Length], Text = $"{words} {n}.", NotedAt = LongAgo }));
        await db.SaveChangesAsync();
    }
}
