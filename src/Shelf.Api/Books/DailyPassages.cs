using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Shelf.Api.Data;

namespace Shelf.Api.Books;

// What the reader chose for a highlight or a quote that came round on Home: the day it may come again, or never.
// One not chosen for has no row, and may come any day.
public sealed class PassageReview
{
    public int Id { get; set; }
    public int ReaderId { get; set; }
    public int? HighlightId { get; set; }
    public int? QuoteId { get; set; }
    public DateOnly ReviewedOn { get; set; }

    // Null for never.
    public DateOnly? NextOn { get; set; }
}

public enum PassageChoice
{
    Keep,
    Less,
    Never,
}

public sealed record DailyPassage(bool Highlight, int Id, int BookId, string Title, string Author, string Text, string? Note, string? Open);

// Waiting is what is left of today's; Chosen is how many of them have been chosen for already.
public sealed record PassagesToday(DailyPassage[] Waiting, int Chosen);

// A few of the reader's own highlights and quotes, brought back to Home each day. The same few all day, however often
// Home is opened, and other ones tomorrow, without anything being written down until the reader chooses.
public static class DailyPassages
{
    public const int ADay = 3;

    // Too few to choose among, and the same ones would come round all the time.
    public const int Fewest = 10;

    // Lately kept is still remembered.
    public const int RestDays = 14;
    public const int KeepDays = 30;
    public const int LessDays = 180;

    public static void Map(RouteGroupBuilder books)
    {
        books.MapPost("/passages/choose", Choose).ExcludeFromDescription();
    }

    public static async Task<PassagesToday> TodayAsync(ShelfDb db, CancellationToken cancellationToken = default)
    {
        // The reader's own only, by the shelf's filters: not a borrower's marks in their books, nor an owner's in a
        // book lent to them.
        var highlights = await db.Highlights.AsNoTracking().Where(mark => mark.Book!.VisitingLinkId == null)
            .Select(mark => new { mark.Id, mark.BookId, mark.NotedAt, mark.Book!.Status }).ToListAsync(cancellationToken);
        var quotes = await db.Quotes.AsNoTracking().Where(quote => quote.Book!.VisitingLinkId == null)
            .Select(quote => new { quote.Id, quote.BookId, quote.NotedAt, quote.Book!.Status }).ToListAsync(cancellationToken);
        if (highlights.Count + quotes.Count < Fewest)
        {
            return new PassagesToday([], 0);
        }

        var today = db.Today;
        var reviews = await db.PassageReviews.AsNoTracking().ToListAsync(cancellationToken);
        var chosen = reviews.ToDictionary(review => (Highlight: review.HighlightId != null, Id: review.HighlightId ?? review.QuoteId ?? 0));
        var rested = DateTimeOffset.UtcNow.AddDays(-RestDays);

        // Those chosen for today stay in the draw, so choosing for one brings no other in its place.
        bool MayCome(bool highlight, int id) => !chosen.TryGetValue((highlight, id), out var review) || review.ReviewedOn == today || review.NextOn <= today;
        var draw = highlights.Select(item => (Highlight: true, item.Id, item.BookId, item.NotedAt, item.Status))
            .Concat(quotes.Select(item => (Highlight: false, item.Id, item.BookId, item.NotedAt, item.Status)))
            .Where(item => item.Status != BookStatus.Reading && item.NotedAt <= rested && MayCome(item.Highlight, item.Id))
            .OrderBy(item => Shuffle(today, item.Highlight, item.Id)).ThenBy(item => item.Id).ToList();

        // From different books where there are enough.
        var picked = draw.DistinctBy(item => item.BookId).Take(ADay).ToList();
        picked.AddRange(draw.Except(picked).Take(ADay - picked.Count));
        var waiting = picked.Where(item => !chosen.TryGetValue((item.Highlight, item.Id), out var review) || review.ReviewedOn != today).ToList();

        var markIds = waiting.Where(item => item.Highlight).Select(item => item.Id).ToList();
        var quoteIds = waiting.Where(item => !item.Highlight).Select(item => item.Id).ToList();
        var texts = (await db.Highlights.AsNoTracking().Where(mark => markIds.Contains(mark.Id))
                .Select(mark => new { mark.Id, mark.BookId, mark.Book!.Title, mark.Book.Author, mark.Text, mark.Note, mark.ChapterIndex, mark.Book.EbookStoredName }).ToListAsync(cancellationToken))
            .Select(mark => new DailyPassage(true, mark.Id, mark.BookId, mark.Title, mark.Author, mark.Text, mark.Note, mark.EbookStoredName is null ? null : $"/library/{mark.BookId}/read?chapter={mark.ChapterIndex}"))
            .Concat((await db.Quotes.AsNoTracking().Where(quote => quoteIds.Contains(quote.Id))
                .Select(quote => new { quote.Id, quote.BookId, quote.Book!.Title, quote.Book.Author, quote.Text }).ToListAsync(cancellationToken))
            .Select(quote => new DailyPassage(false, quote.Id, quote.BookId, quote.Title, quote.Author, quote.Text, null, null)))
            .ToDictionary(item => (item.Highlight, item.Id));
        return new PassagesToday([.. waiting.Select(item => texts.GetValueOrDefault((item.Highlight, item.Id))).OfType<DailyPassage>()], picked.Count - waiting.Count);
    }

    // False for a passage that isn't this reader's.
    public static async Task<bool> ChooseAsync(ShelfDb db, bool highlight, int id, PassageChoice choice, CancellationToken cancellationToken = default)
    {
        if (!(highlight ? await db.Highlights.AnyAsync(mark => mark.Id == id, cancellationToken) : await db.Quotes.AnyAsync(quote => quote.Id == id, cancellationToken)))
        {
            return false;
        }

        var review = await db.PassageReviews.FirstOrDefaultAsync(item => highlight ? item.HighlightId == id : item.QuoteId == id, cancellationToken);
        if (review is null)
        {
            review = new PassageReview { ReaderId = db.ReaderId, HighlightId = highlight ? id : null, QuoteId = highlight ? null : id };
            db.PassageReviews.Add(review);
        }

        review.ReviewedOn = db.Today;
        review.NextOn = choice switch { PassageChoice.Keep => db.Today.AddDays(KeepDays), PassageChoice.Less => db.Today.AddDays(LessDays), _ => null };
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public static Task<int> KeptOffAsync(ShelfDb db, CancellationToken cancellationToken = default) =>
        db.PassageReviews.CountAsync(review => review.NextOn == null, cancellationToken);

    public static Task<int> BringBackAsync(ShelfDb db, CancellationToken cancellationToken = default) =>
        db.PassageReviews.Where(review => review.NextOn == null).ExecuteDeleteAsync(cancellationToken);

    // Home's buttons are a plain form, as its Arrange form is; back to where they were.
    private static async Task<RedirectHttpResult> Choose(IFormCollection form, ShelfDb db, CancellationToken cancellationToken)
    {
        var done = form["passage"].FirstOrDefault()?.Split(':') is [var kind and ("highlight" or "quote"), var number] && int.TryParse(number, out var id)
            && Enum.TryParse<PassageChoice>(form["choice"].FirstOrDefault(), ignoreCase: true, out var choice) && Enum.IsDefined(choice)
            && await ChooseAsync(db, kind == "highlight", id, choice, cancellationToken);
        return TypedResults.Redirect(done ? $"/?passage={form["choice"].First()!.ToLowerInvariant()}#passages" : "/#passages");
    }

    // An order for the day: the same whenever it is asked for that day, and another the next (FNV-1a, with a last stir).
    private static ulong Shuffle(DateOnly day, bool highlight, int id)
    {
        var hash = 14695981039346656037UL;
        foreach (var part in new[] { day.DayNumber, highlight ? 1 : 2, id })
        {
            for (var shift = 0; shift < 32; shift += 8)
            {
                hash = (hash ^ (byte)(part >> shift)) * 1099511628211UL;
            }
        }

        hash = (hash ^ (hash >> 33)) * 0xff51afd7ed558ccdUL;
        return hash ^ (hash >> 33);
    }
}
