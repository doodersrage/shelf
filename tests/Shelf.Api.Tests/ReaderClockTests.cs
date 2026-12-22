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

public sealed class ReaderClockTests(ShelfApiFactory factory) : IClassFixture<ShelfApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    // Whatever the hour in UTC, one of these is on another day: fourteen hours ahead, or eleven behind.
    private static string ZoneOnAnotherDay()
    {
        var utc = DateOnly.FromDateTime(DateTime.UtcNow);
        return ReaderClock.Today("Pacific/Kiritimati") != utc ? "Pacific/Kiritimati" : "Pacific/Pago_Pago";
    }

    [Fact]
    public void A_day_is_the_day_where_the_reader_is()
    {
        var zone = ZoneOnAnotherDay();
        Assert.NotEqual(DateOnly.FromDateTime(DateTime.UtcNow), ReaderClock.Today(zone));
        Assert.Equal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.Local).DateTime), ReaderClock.Today(null));
        Assert.Equal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.Local).DateTime), ReaderClock.Today("Not/AZone"));
        Assert.True(ReaderClock.IsZone("America/Chicago"));
        Assert.False(ReaderClock.IsZone("Not/AZone"));
    }

    // The browser's guess is kept only until the reader chooses; a choice is kept; a name that isn't a zone is
    // refused; and a book finished is finished on the reader's day, not the server's.
    [Fact]
    public async Task A_reader_keeps_a_time_zone_and_their_days_follow_it()
    {
        var reader = await factory.SignUpAsync("Clock Reader");
        var zone = ZoneOnAnotherDay();
        Assert.Equal(HttpStatusCode.NoContent, (await reader.PutAsJsonAsync("/settings/timezone", new TimeZoneRequest(zone, OnlyIfUnset: true), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await reader.PutAsJsonAsync("/settings/timezone", new TimeZoneRequest("Europe/London", OnlyIfUnset: true), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PutAsJsonAsync("/settings/timezone", new TimeZoneRequest("Not/AZone"), JsonOptions)).StatusCode);
        Assert.Contains($"value=\"{zone}\" selected", (await reader.GetStringAsync("/account")).Replace("selected=\"\"", "selected"));

        var book = (await (await reader.PostAsJsonAsync("/books", new CreateBookRequest("Read Late", "Someone", BookStatus.Reading, null), JsonOptions)).Content.ReadFromJsonAsync<BookResponse>(JsonOptions))!;
        await reader.PutAsJsonAsync($"/books/{book.Id}", new UpdateBookRequest("Read Late", "Someone", BookStatus.Finished, null), JsonOptions);
        Assert.Equal(ReaderClock.Today(zone), (await reader.GetFromJsonAsync<BookResponse>($"/books/{book.Id}", JsonOptions))!.FinishedOn);
    }

    // 02:30 in UTC on the first of the month is still the evening before in New York.
    [Fact]
    public async Task What_is_noted_in_the_evening_is_that_days_in_the_journal_in_a_reads_count_and_on_the_calendar()
    {
        var reader = await factory.SignUpAsync("Evening Reader");
        await reader.PutAsJsonAsync("/settings/timezone", new TimeZoneRequest("America/New_York"), JsonOptions);
        var book = (await (await reader.PostAsJsonAsync("/books", new CreateBookRequest("Read at Dusk", "Some Writer", BookStatus.Reading, null), JsonOptions)).Content.ReadFromJsonAsync<BookResponse>(JsonOptions))!;
        await using var scope = factory.Services.CreateAsyncScope();
        var id = await factory.ReaderIdAsync("Evening Reader");
        scope.ServiceProvider.GetRequiredService<ShelfReader>().Use(id);
        var db = scope.ServiceProvider.GetRequiredService<ShelfDb>();
        db.Quotes.Add(new Quote { BookId = book.Id, Text = "Dusk in June.", NotedAt = new DateTimeOffset(2025, 7, 1, 2, 30, 0, TimeSpan.Zero) });
        db.Quotes.Add(new Quote { BookId = book.Id, Text = "The year's last.", NotedAt = new DateTimeOffset(2026, 1, 1, 2, 30, 0, TimeSpan.Zero) });
        db.PastReads.Add(new PastRead { BookId = book.Id, StartedOn = new DateOnly(2025, 6, 1), FinishedOn = new DateOnly(2025, 6, 30) });
        await db.SaveChangesAsync();

        var quotes = (await Journal.YearAsync(db, 2025)).Where(item => item.Kind == JournalKind.Quote).ToDictionary(item => item.Text!, item => item.Date);
        Assert.Equal(new DateOnly(2025, 6, 30), quotes["Dusk in June."]);
        Assert.Equal(new DateOnly(2025, 12, 31), quotes["The year's last."]);
        Assert.DoesNotContain(await Journal.YearAsync(db, 2026), item => item.Kind == JournalKind.Quote);
        Assert.Equal([1, 1], (await Rereads.ThroughsAsync(db, book.Id))!.Select(read => read.Quotes));

        // A Kindle's own clock, with no zone, is taken for the reader's.
        await KindleClippings.ImportAsync(db, scope.ServiceProvider.GetRequiredService<EbookStore>(),
            "Read at Dusk (Writer, Some)\r\n- Your Highlight on page 3 | Location 40-42 | Added on Sunday, 5 October 2025 23:15:00\r\n\r\nLate words.\r\n==========\r\n", CancellationToken.None);
        Assert.Equal(new DateTimeOffset(2025, 10, 6, 3, 15, 0, TimeSpan.Zero), (await db.Quotes.SingleAsync(quote => quote.Text == "Late words.")).NotedAt);

        // A club's evening meeting is on the day it meets, as the time beside it says.
        var club = new Club { OwnerId = id, Name = "Dusk readers", CreatedAt = DateTimeOffset.UtcNow };
        club.Members.Add(new ClubMember { ReaderId = id });
        var pick = new ClubBook { Club = club, Title = "Read at Dusk", Author = "Some Writer", AddedById = id };
        db.ClubMeetings.Add(new ClubMeeting { Club = club, Book = pick, At = new DateTimeOffset(2025, 7, 1, 2, 30, 0, TimeSpan.Zero), TimeZone = "America/New_York", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var meeting = Assert.Single(await HouseholdCalendar.ItemsAsync(db, id, DateOnly.MinValue, DateOnly.MaxValue), item => item.Kind == CalendarKind.Meeting);
        Assert.Equal(new DateOnly(2025, 6, 30), meeting.Day);
    }
}
