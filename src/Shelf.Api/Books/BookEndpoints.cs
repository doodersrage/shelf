using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Shelf.Api.Data;

namespace Shelf.Api.Books;

public static class BookEndpoints
{
    public static RouteGroupBuilder MapBooks(this IEndpointRouteBuilder app)
    {
        var books = app.MapGroup("/books").WithTags("Books").RequireAuthorization();

        books.MapGet("/", ListBooks);
        books.MapGet("/stats", GetStats).WithTags("Shelf");
        books.MapGet("/export", ExportLibrary).WithTags("Shelf");
        books.MapPost("/import", ImportLibrary).WithTags("Shelf");
        books.MapGet("/export/full", ExportEverything).WithTags("Shelf");
        books.MapGet("/export/folders", ExportFolders).WithTags("Shelf");
        books.MapPost("/import/full", ImportEverything).DisableAntiforgery().WithTags("Shelf");
        books.MapPost("/import/csv", ImportCsv).DisableAntiforgery().WithTags("Shelf");
        books.MapGet("/reminders", Asking.Remind).WithTags("Lending");
        books.MapGet("/search", Search.Find);
        books.MapGet("/shelves", Asking.Shelves).WithTags("Lending");
        books.MapGet("/shelves/{id:int}", Asking.Shelf).WithTags("Lending");
        books.MapPut("/shelves/open", Asking.OpenShelf).WithTags("Lending");
        books.MapGet("/asks", Asking.Asks).WithTags("Lending");
        books.MapPost("/asks/{id:int}/lend", Asking.LendAsk).WithTags("Lending");
        books.MapDelete("/asks/{id:int}", Asking.DropAsk).WithTags("Lending");
        books.MapGet("/lookup", LookupBook);
        books.MapGet("/pick", PickBook);
        books.MapGet("/authors", ListAuthors);
        books.MapGet("/series", ListSeries);
        books.MapGet("/series/alerts", async (ShelfDb db, CancellationToken cancellationToken) => TypedResults.Ok(await SeriesWatch.ListAsync(db, cancellationToken)));
        books.MapPost("/series/alerts/{id:int}/want", async Task<IResult> (int id, ShelfDb db, CancellationToken cancellationToken) =>
            await SeriesWatch.WantAsync(db, id, cancellationToken) is int bookId ? TypedResults.Created($"/books/{bookId}", new { id = bookId }) : TypedResults.NotFound());
        books.MapDelete("/series/alerts/{id:int}", async Task<IResult> (int id, ShelfDb db, CancellationToken cancellationToken) =>
            await SeriesWatch.DismissAsync(db, id, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound());
        books.MapPost("/series/alerts/check", async Task<IResult> (ShelfDb db, SeriesWatch watch, CancellationToken cancellationToken) =>
            await watch.CheckAsync(db.ReaderId, cancellationToken) is int found ? TypedResults.Ok(new { found }) : TypedResults.Conflict());
        books.MapPost("/home", ArrangeHome).ExcludeFromDescription();
        DailyPassages.Map(books);
        books.MapGet("/places", ListPlaces);
        books.MapGet("/recommenders", ListRecommenders);
        books.MapGet("/quotes", ListAllQuotes);
        books.MapGet("/calendar", GetCalendar);
        books.MapGet("/years", ListYears);
        books.MapGet("/loans", ListLoans);
        books.MapGet("/copies", ListCopies);
        books.MapGet("/{id:int}", GetBook);
        books.MapPost("/", CreateBook);
        books.MapPost("/import/files", ImportEndpoints.Import).DisableAntiforgery();
        books.MapPost("/bulk", Bulk.Apply);
        books.MapPut("/{id:int}", UpdateBook);
        books.MapDelete("/{id:int}", DeleteBook);
        books.MapGet("/{id:int}/quotes", ListQuotes);
        books.MapPost("/{id:int}/quotes", CreateQuote);
        books.MapDelete("/{id:int}/quotes/{quoteId:int}", DeleteQuote);
        books.MapPost("/{id:int}/sessions", CreateSession);
        books.MapDelete("/{id:int}/sessions/{sessionId:int}", DeleteSession);
        books.MapPost("/{id:int}/return", ReturnBook);
        books.MapPost("/{id:int}/lend", Lending.Lend).WithTags("Lending");
        books.MapGet("/{id:int}/place", Lending.Place);
        books.MapGet("/{id:int}/cover", Covers.File);
        books.MapPost("/{id:int}/kindle", Kindle.Send);
        books.MapPost("/highlights/koreader", KoreaderHighlights.Upload).DisableAntiforgery();
        books.MapPost("/highlights/kindle", KindleClippings.Upload).DisableAntiforgery();
        books.MapPost("/reading-time/koreader", KoreaderStats.Upload).DisableAntiforgery();
        books.MapPost("/{id:int}/cover", Covers.Upload).DisableAntiforgery();
        books.MapDelete("/{id:int}/cover", Covers.Remove);
        books.MapGet("/{id:int}/notes.md", NotesExport.Book);
        books.MapGet("/notes.zip", NotesExport.All);
        books.MapPut("/{id:int}/place", Lending.KeepPlace);
        books.MapPost("/{id:int}/ask", Asking.Ask).WithTags("Lending");
        books.MapGet("/borrowed", Lending.Borrowed).WithTags("Lending");
        books.MapPost("/borrowed/{id:int}/return", Lending.GiveBack).WithTags("Lending");
        books.MapPost("/{id:int}/enrich", EnrichBook);
        books.MapGet("/{id:int}/highlights", EbookEndpoints.ListHighlights);
        books.MapPost("/{id:int}/highlights", EbookEndpoints.CreateHighlight);
        books.MapPut("/{id:int}/highlights/{highlightId:int}", EbookEndpoints.UpdateHighlight);
        books.MapDelete("/{id:int}/highlights/{highlightId:int}", EbookEndpoints.DeleteHighlight);
        books.MapPost("/{id:int}/ebook", EbookEndpoints.Upload).DisableAntiforgery();
        books.MapDelete("/{id:int}/ebook", EbookEndpoints.Remove);
        books.MapGet("/{id:int}/ebook/file", EbookEndpoints.File);
        books.MapGet("/{id:int}/ebook/download", EbookEndpoints.Download);
        books.MapGet("/{id:int}/ebook/chapters/{index:int}", EbookEndpoints.Chapter);
        books.MapGet("/{id:int}/ebook/assets/{*path}", EbookEndpoints.Asset);
        books.MapGet("/{id:int}/ebook/pages/{index:int}", EbookEndpoints.ComicPage);
        books.MapGet("/{id:int}/ebook/ocr/{page:int}", OcrRules.Page);
        books.MapPost("/{id:int}/audio", AudioEndpoints.Upload).DisableAntiforgery();
        books.MapDelete("/{id:int}/audio", AudioEndpoints.Remove);
        books.MapGet("/{id:int}/audio/tracks/{index:int}", AudioEndpoints.Track);
        AudioPlayback.Map(books);
        Collections.Map(books);
        CustomFields.Map(books);
        EbookFormats.Map(books);
        AudioTagging.Map(books);
        Playlists.Map(books);
        AudioFeeds.Map(books);
        CastLinks.Map(app, books);
        ListeningSessions.Map(books);
        Narrators.Map(books);
        Households.Map(books);
        ReadingTime.Map(books);
        YearReview.Map(books);
        Merging.Map(books);
        ImportJobs.Map(books);
        YearCard.Map(books);
        WordLookups.Map(books);
        Clubs.Map(books);
        ClubMeetings.Map(books);
        Rereads.Map(books);
        Journal.Map(books);
        BookLinks.Map(books);
        CopyPhotos.Map(books);
        ReadingGoals.Map(books);
        EventFeed.Map(books);
        Audible.Map(books);
        NextReadsRules.Map(books);
        ReadAlongService.Map(books);
        ChapterEditing.Map(books);
        Recaps.Map(books);
        M4bService.Map(books);
        History.Map(books);
        Trash.Map(books);
        LoanHistory.Map(books);
        Scanning.Map(books);
        ShelfPhotos.Map(books);
        Jump.Map(books);
        FileCheck.Map(books);
        DetailReview.Map(books);
        BackupCheck.Map(books);
        ImportRecipes.Map(books);
        ReadingDna.Map(books);
        HouseholdCalendar.Map(books);
        Research.Map(books);
        Vocabulary.Map(books);
        PlaceTree.Map(books);
        Positions.Map(books);
        Automations.Map(books);
        Lifecycle.Map(books);
        ReadingQueue.Map(books);
        NoteSearch.Map(books);
        Concierge.Map(books);
        Legacy.Map(books);

        // Another shelf reaches these with a device key; the rest of the API needs a signed-in reader.
        var sync = app.MapGroup("/books/sync").WithTags("Shelf").RequireAuthorization(SyncEndpoints.Policy);
        sync.MapGet("/", SyncEndpoints.Catalog);
        sync.MapPost("/books", SyncEndpoints.Ensure);
        sync.MapGet("/{key}/ebook", SyncEndpoints.Ebook);
        sync.MapPost("/{key}/ebook", SyncEndpoints.UploadEbook).DisableAntiforgery();
        sync.MapGet("/{key}/format/{format}", SyncEndpoints.Format);
        sync.MapPost("/{key}/format", SyncEndpoints.UploadFormat).DisableAntiforgery();
        sync.MapGet("/{key}/audio", SyncEndpoints.Audio);
        sync.MapPost("/{key}/audio", SyncEndpoints.UploadAudio).DisableAntiforgery();
        sync.MapPut("/{key}/progress", SyncEndpoints.Progress);

        app.MapGet("/settings", GetSettings).WithTags("Shelf").RequireAuthorization();
        app.MapPut("/settings", UpdateSettings).WithTags("Shelf").RequireAuthorization();
        app.MapPut("/settings/timezone", SetTimeZone).WithTags("Shelf").RequireAuthorization();

        return books;
    }

    private static async Task<Ok<BookResponse[]>> ListBooks(
        ShelfDb db,
        HttpContext http,
        CancellationToken cancellationToken,
        string? q = null,
        BookStatus? status = null,
        string? tag = null,
        string? author = null,
        bool? loved = null,
        bool? loaned = null,
        BookFormat? format = null,
        string? series = null,
        string? place = null,
        string? recommendedBy = null,
        string? loanedTo = null,
        string? sort = null,
        int? skip = null,
        int? take = null,
        int? field = null,
        string? value = null,
        string? narrator = null)
    {
        var books = await BookRules.Filtered(db.Books, q, status, tag, author, loved, loaned, format, series, place, recommendedBy, loanedTo, field, value, narrator)
            .AsNoTracking()
            .WithDetails()
            .ToListAsync(cancellationToken);

        // skip and take page through a large shelf; the total comes back in X-Total-Count.
        IEnumerable<Book> page = BookRules.Sort(books, sort);
        if (skip is not null || take is not null)
        {
            http.Response.Headers["X-Total-Count"] = books.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            page = page.Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 100, 1, 500));
        }

        return TypedResults.Ok(page.Select(BookResponse.From).ToArray());
    }

    private static async Task<Ok<ShelfStatsResponse>> GetStats(ShelfDb db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await BookRules.SummarizeAsync(db, cancellationToken));

    private static async Task<Results<Ok<BookResponse>, NotFound>> GetBook(
        int id,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var book = await db.Books.AsNoTracking().WithDetails().FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        return book is null ? TypedResults.NotFound() : TypedResults.Ok(BookResponse.From(book));
    }

    private static async Task<Results<Created<BookResponse>, ValidationProblem>> CreateBook(
        CreateBookRequest request,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var write = request.ToWrite();
        var problems = BookRules.Validate(write);
        if (problems is not null)
        {
            return TypedResults.ValidationProblem(problems);
        }

        var book = new Book
        {
            Title = write.Title.Trim(),
            Author = write.Author.Trim(),
        };
        BookRules.Apply(book, write, today: db.Today);
        db.Books.Add(book);
        await BookRules.SyncTagsAsync(db, book, write.Tags, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await BookRules.RemoveUnusedTagsAsync(db, cancellationToken);
        return TypedResults.Created($"/books/{book.Id}", BookResponse.From(book));
    }

    private static async Task<Results<Ok<BookResponse>, NotFound, ValidationProblem>> UpdateBook(
        int id,
        UpdateBookRequest request,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var write = request.ToWrite();
        var problems = BookRules.Validate(write);
        if (problems is not null)
        {
            return TypedResults.ValidationProblem(problems);
        }

        var book = await db.Books.Include(existing => existing.Tags).FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (book is null)
        {
            return TypedResults.NotFound();
        }

        BookRules.Apply(book, write, today: db.Today);
        await BookRules.SyncTagsAsync(db, book, write.Tags, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await BookRules.RemoveUnusedTagsAsync(db, cancellationToken);
        await db.Entry(book).Collection(existing => existing.Quotes).LoadAsync(cancellationToken);
        await db.Entry(book).Collection(existing => existing.Sessions).LoadAsync(cancellationToken);
        return TypedResults.Ok(BookResponse.From(book));
    }

    // Into the trash, with all that is the book's, to be brought back for a while.
    private static async Task<Results<NoContent, NotFound>> DeleteBook(
        int id,
        ShelfDb db,
        EbookStore store,
        AudioStore audio,
        CoverStore covers,
        CancellationToken cancellationToken)
    {
        return await Trash.DeleteBooksAsync(db, store, audio, covers, [id], cancellationToken: cancellationToken) > 0
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<QuoteResponse[]>, NotFound>> ListQuotes(
        int id,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var exists = await db.Books.AnyAsync(book => book.Id == id, cancellationToken);
        if (!exists)
        {
            return TypedResults.NotFound();
        }

        var quotes = await db.Quotes.AsNoTracking()
            .Where(quote => quote.BookId == id)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(quotes
            .OrderBy(quote => quote.NotedAt)
            .ThenBy(quote => quote.Id)
            .Select(QuoteResponse.From)
            .ToArray());
    }

    private static async Task<Results<Created<QuoteResponse>, NotFound, ValidationProblem>> CreateQuote(
        int id,
        CreateQuoteRequest request,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var book = await db.Books.FirstOrDefaultAsync(existing => existing.Id == id, cancellationToken);
        if (book is null)
        {
            return TypedResults.NotFound();
        }

        var problems = BookRules.ValidateQuote(request.Text, request.Page, book.Pages);
        if (problems is not null)
        {
            return TypedResults.ValidationProblem(problems);
        }

        var quote = new Quote
        {
            BookId = book.Id,
            Text = request.Text.Trim(),
            Page = request.Page,
            NotedAt = DateTimeOffset.UtcNow,
        };
        db.Quotes.Add(quote);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/books/{book.Id}/quotes/{quote.Id}", QuoteResponse.From(quote));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteQuote(
        int id,
        int quoteId,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var quote = await db.Quotes.FirstOrDefaultAsync(
            existing => existing.Id == quoteId && existing.BookId == id,
            cancellationToken);
        if (quote is null)
        {
            return TypedResults.NotFound();
        }

        await Trash.DeleteRowAsync(db, quote, TrashKind.Quote, id, quote.Text, await TitleAsync(db, id, cancellationToken), cancellationToken);
        return TypedResults.NoContent();
    }

    // Where the reader is, as an IANA time zone, for the days they read on. onlyIfUnset: the browser's own guess,
    // kept only when the reader hasn't chosen one.
    private static async Task<Results<NoContent, ValidationProblem>> SetTimeZone(TimeZoneRequest request, ShelfDb db, CancellationToken cancellationToken)
    {
        if (request.Zone is { Length: > 0 } given && !ReaderClock.IsZone(given))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["Zone"] = [Localization.Words.T("That isn't a time zone Shelf knows.")] });
        }

        var me = await db.Readers.FirstAsync(reader => reader.Id == db.ReaderId, cancellationToken);
        if (!request.OnlyIfUnset || me.TimeZone is null)
        {
            me.TimeZone = string.IsNullOrWhiteSpace(request.Zone) ? null : request.Zone;
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Ok<LibraryExport>> ExportLibrary(ShelfDb db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await Backup.ExportAsync(db, cancellationToken));

    private static async Task<TempFileResult> ExportEverything(
        ShelfDb db,
        EbookStore ebooks,
        AudioStore audio,
        CoverStore covers,
        CancellationToken cancellationToken)
    {
        var path = TempFileResult.NewPath(".zip");
        try
        {
            await Backup.WriteShelfAsync(db, ebooks, audio, covers, path, cancellationToken);
        }
        catch
        {
            // Cancelled or failed partway: the half-made zip goes.
            File.Delete(path);
            throw;
        }

        return new TempFileResult(path, "application/zip", $"shelf-backup-{DateTime.UtcNow:yyyy-MM-dd}.zip");
    }

    // The books as Author/Title folders, as Calibre lays them out, each with its files and a metadata.opf.
    private static async Task<TempFileResult> ExportFolders(ShelfDb db, EbookStore ebooks, AudioStore audio, CoverStore covers, CancellationToken cancellationToken)
    {
        var path = TempFileResult.NewPath(".zip");
        try
        {
            await FolderExport.WriteAsync(db, ebooks, audio, covers, path, cancellationToken);
        }
        catch
        {
            File.Delete(path);
            throw;
        }

        return new TempFileResult(path, "application/zip", $"shelf-folders-{DateTime.UtcNow:yyyy-MM-dd}.zip");
    }

    // A Goodreads or StoryGraph export. Like the other uploads, it answers the Backup page's form with a redirect back.
    private static async Task<RedirectHttpResult> ImportCsv(IFormFile? file, ShelfDb db, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0 || file.Length > 20 * 1024 * 1024)
        {
            return TypedResults.Redirect("/backup?csv=unreadable");
        }

        using var reader = new StreamReader(file.OpenReadStream(), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var library = LibraryCsv.Read(await reader.ReadToEndAsync(cancellationToken));
        if (library is null)
        {
            return TypedResults.Redirect("/backup?csv=unreadable");
        }

        var result = await BookRules.ImportCsvAsync(db, library, cancellationToken);
        return TypedResults.Redirect($"/backup?csv=done&source={library.Source}&added={result.Added}&updated={result.Updated}&skipped={result.Skipped}&unusable={library.Unusable}");
    }

    // Like the e-book upload, this answers the form on the Backup page with a redirect back to it.
    private static async Task<RedirectHttpResult> ImportEverything(
        IFormFile? file,
        ShelfDb db,
        EbookStore ebooks,
        AudioStore audio,
        CoverStore covers,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return TypedResults.Redirect("/backup?restore=unreadable");
        }

        var path = TempFileResult.NewPath(".zip");
        try
        {
            await using (var output = File.Create(path))
            {
                await file.CopyToAsync(output, cancellationToken);
            }

            RestoreResult? result;
            try
            {
                result = await Backup.RestoreShelfAsync(db, ebooks, audio, covers, path, cancellationToken);
            }
            catch (InvalidDataException)
            {
                result = null;
            }

            if (result is not null)
            {
                await Readers.Audit.NoteAsync(db, Localization.Words.Say("Restored a backup"), detail: $"{result.Added} books added, {result.Skipped} already there, {result.Files} files, {result.Collections} collections, {result.Loans} past loans", cancellationToken: cancellationToken);
            }

            return TypedResults.Redirect(result is null
                ? "/backup?restore=unreadable"
                : $"/backup?restore=done&added={result.Added}&skipped={result.Skipped}&files={result.Files}&damaged={result.Damaged}&collections={result.Collections}&loans={result.Loans}&lost={result.Lost}");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<Results<Ok<ImportResult>, ValidationProblem>> ImportLibrary(
        LibraryExport export,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        if (export.Books is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Books"] = [Localization.Words.T("A backup needs a books list.")],
            });
        }

        if (export.YearlyGoal is < 0 or > 1000)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["YearlyGoal"] = [Localization.Words.T("The yearly goal must be between 0 and 1000.")],
            });
        }

        return TypedResults.Ok(await BookRules.ImportAsync(db, export, cancellationToken));
    }

    private static async Task<Ok<QuoteListItem[]>> ListAllQuotes(
        ShelfDb db,
        CancellationToken cancellationToken,
        string? q = null)
    {
        var quotes = await db.Quotes.AsNoTracking()
            .Join(
                db.Books.AsNoTracking(),
                quote => quote.BookId,
                book => book.Id,
                (quote, book) => new QuoteListItem(quote.Id, book.Id, book.Title, book.Author, quote.Text, quote.Page, quote.NotedAt))
            .ToListAsync(cancellationToken);

        var ordered = quotes.OrderByDescending(quote => quote.NotedAt).ThenByDescending(quote => quote.Id);
        return TypedResults.Ok(BookRules.MatchingQuotes(ordered, q).ToArray());
    }

    private static async Task<Results<Created<ReadingSessionResponse>, NotFound, ValidationProblem>> CreateSession(
        int id,
        CreateSessionRequest request,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var book = await db.Books.FirstOrDefaultAsync(existing => existing.Id == id, cancellationToken);
        if (book is null)
        {
            return TypedResults.NotFound();
        }

        var problems = BookRules.ValidateSession(request, book.Pages);
        if (problems is not null)
        {
            return TypedResults.ValidationProblem(problems);
        }

        var session = new ReadingSession
        {
            BookId = book.Id,
            Date = request.Date ?? db.Today,
            FromPage = request.FromPage,
            ToPage = request.ToPage,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
        };
        db.Sessions.Add(session);
        BookRules.AdvanceProgress(book, session.ToPage);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/books/{book.Id}/sessions/{session.Id}", ReadingSessionResponse.From(session));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteSession(
        int id,
        int sessionId,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var session = await db.Sessions.FirstOrDefaultAsync(
            existing => existing.Id == sessionId && existing.BookId == id,
            cancellationToken);
        if (session is null)
        {
            return TypedResults.NotFound();
        }

        await Trash.DeleteRowAsync(db, session, TrashKind.Session, id, await TitleAsync(db, id, cancellationToken) ?? "", session.Date.Medium(), cancellationToken);
        return TypedResults.NoContent();
    }

    private static Task<string?> TitleAsync(ShelfDb db, int id, CancellationToken cancellationToken) =>
        db.Books.Where(book => book.Id == id).Select(book => book.Title).FirstOrDefaultAsync(cancellationToken);

    private static async Task<Ok<ShelfSettingsResponse>> GetSettings(ShelfDb db, CancellationToken cancellationToken)
    {
        var goals = await BookRules.GetGoalsAsync(db, cancellationToken);
        return TypedResults.Ok(new ShelfSettingsResponse(goals.Books, goals.Pages, goals.Hours));
    }

    private static async Task<Results<Ok<ShelfSettingsResponse>, ValidationProblem>> UpdateSettings(
        UpdateSettingsRequest request,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        await BookRules.SetGoalsAsync(db, request.YearlyGoal, request.PagesGoal, request.HoursGoal, cancellationToken);
        var goals = await BookRules.GetGoalsAsync(db, cancellationToken);
        return TypedResults.Ok(new ShelfSettingsResponse(goals.Books, goals.Pages, goals.Hours));
    }

    // Not found is the catalogs' answer; 503 says none could be asked, so the caller knows to try again.
    private static async Task<Results<Ok<CatalogMatch>, NotFound, ProblemHttpResult>> LookupBook(
        IBookLookup lookup,
        CancellationToken cancellationToken,
        string? isbn = null,
        string? title = null,
        string? author = null)
    {
        var match = await lookup.FindAsync(isbn, title, author, cancellationToken);
        if (match is null && lookup.CouldNotAsk)
        {
            return TypedResults.Problem(Localization.Words.T("The book catalogs couldn't be reached, so nothing was looked up. Try again a little later, or fill in the details yourself."), statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return match is null ? TypedResults.NotFound() : TypedResults.Ok(match);
    }

    private static async Task<Results<Ok<BookResponse>, NotFound>> EnrichBook(
        int id,
        ShelfDb db,
        IBookLookup lookup,
        CancellationToken cancellationToken)
    {
        var book = await db.Books.WithDetails().FirstOrDefaultAsync(existing => existing.Id == id, cancellationToken);
        if (book is null)
        {
            return TypedResults.NotFound();
        }

        var match = await lookup.FindAsync(book.Isbn, book.Title, book.Author, cancellationToken);
        if (match is not null)
        {
            var tags = book.Tags.Select(tag => tag.Name).ToList();
            if (BookRules.FillEmpty(book, match, tags))
            {
                await BookRules.SyncTagsAsync(db, book, tags, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await BookRules.RemoveUnusedTagsAsync(db, cancellationToken);
            }
        }

        return TypedResults.Ok(BookResponse.From(book));
    }

    // Marked back, with the state it came back in and a note for the loan's record, when given.
    private static async Task<Results<Ok<BookResponse>, NotFound>> ReturnBook(
        int id,
        [FromBody] ReturnRequest? request,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        if (!await db.Books.AnyAsync(existing => existing.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        await LoanHistory.ReturnAsync(db, id, request?.Condition, request?.Note, cancellationToken);
        var book = await db.Books.AsNoTracking().WithDetails().FirstAsync(existing => existing.Id == id, cancellationToken);
        return TypedResults.Ok(BookResponse.From(book));
    }

    private static async Task<Results<Ok<BookResponse>, NotFound>> PickBook(
        ShelfDb db,
        CancellationToken cancellationToken,
        BookStatus? status = null)
    {
        var chosen = status ?? BookStatus.Want;
        var books = await db.Books.AsNoTracking()
            .WithDetails()
            .Where(book => book.Status == chosen)
            .OrderBy(book => book.Id)
            .ToListAsync(cancellationToken);
        var pick = BookRules.Pick(books, chosen, db.Today);
        return pick is null ? TypedResults.NotFound() : TypedResults.Ok(BookResponse.From(pick));
    }

    private static async Task<Ok<AuthorCount[]>> ListAuthors(ShelfDb db, CancellationToken cancellationToken)
    {
        var authors = await db.Books.AsNoTracking().Select(book => book.Author).ToListAsync(cancellationToken);
        return TypedResults.Ok(BookRules.AuthorCounts(authors));
    }

    private static async Task<Ok<SeriesShelf[]>> ListSeries(ShelfDb db, CancellationToken cancellationToken)
    {
        var books = await db.Books.AsNoTracking()
            .Where(book => book.Series != null)
            .Select(book => new Book
            {
                Title = book.Title,
                Author = book.Author,
                Id = book.Id,
                Series = book.Series,
                SeriesNumber = book.SeriesNumber,
                Status = book.Status,
            })
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(BookRules.SeriesShelves(books));
    }

    // Home's Arrange form, which works without the page holding a connection open; back to Home with it open.
    private static async Task<RedirectHttpResult> ArrangeHome(
        IFormCollection form,
        ShelfDb db,
        CancellationToken cancellationToken)
    {
        var shown = form["shown"].OfType<string>().ToList();
        var sections = BookRules.ArrangeHome(await BookRules.GetHomeSectionsAsync(db, cancellationToken), shown, form["move"].FirstOrDefault());
        await BookRules.SetHomeSectionsAsync(db, sections, cancellationToken);
        return TypedResults.Redirect("/?arrange=1#arrange-home");
    }

    private static async Task<Ok<PlaceCount[]>> ListPlaces(ShelfDb db, CancellationToken cancellationToken)
    {
        var locations = await db.Books.AsNoTracking().Select(book => book.Location).ToListAsync(cancellationToken);
        return TypedResults.Ok(BookRules.Places(locations));
    }

    private static async Task<Results<Ok<ReadingMonth>, BadRequest>> GetCalendar(
        ShelfDb db,
        CancellationToken cancellationToken,
        int? year = null,
        int? month = null)
    {
        var today = db.Today;
        var chosenYear = year ?? today.Year;
        var chosenMonth = month ?? today.Month;
        if (chosenMonth is < 1 or > 12 || chosenYear is < 1 or > 9999)
        {
            return TypedResults.BadRequest();
        }

        var dates = await db.Sessions.AsNoTracking().Select(session => session.Date).ToListAsync(cancellationToken);
        return TypedResults.Ok(new ReadingMonth(chosenYear, chosenMonth, BookRules.ReadingDays(dates, chosenYear, chosenMonth)));
    }

    private static async Task<Ok<LoanCount[]>> ListLoans(ShelfDb db, CancellationToken cancellationToken)
    {
        var loans = await db.Books.AsNoTracking()
            .Select(book => new { book.LoanedTo, book.DueOn })
            .ToListAsync(cancellationToken);
        var today = db.Today;
        return TypedResults.Ok(BookRules.Loans(loans.Select(loan => (loan.LoanedTo, loan.DueOn)), today));
    }

    private static async Task<Ok<ConditionGroup[]>> ListCopies(ShelfDb db, CancellationToken cancellationToken)
    {
        var books = await db.Books.AsNoTracking()
            .Where(book => book.Condition != null)
            .Select(book => new Book
            {
                Id = book.Id,
                Title = book.Title,
                Author = book.Author,
                Condition = book.Condition,
                Acquisition = book.Acquisition,
            })
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(BookRules.ByCondition(books));
    }

    private static async Task<Ok<FinishedYear[]>> ListYears(ShelfDb db, CancellationToken cancellationToken)
    {
        var books = await db.Books.AsNoTracking()
            .Where(book => book.Status == BookStatus.Finished)
            .Select(book => new Book
            {
                Id = book.Id,
                Title = book.Title,
                Author = book.Author,
                Status = book.Status,
                FinishedOn = book.FinishedOn,
            })
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(BookRules.FinishedByYear(books));
    }

    private static async Task<Ok<RecommenderCount[]>> ListRecommenders(ShelfDb db, CancellationToken cancellationToken)
    {
        var names = await db.Books.AsNoTracking().Select(book => book.RecommendedBy).ToListAsync(cancellationToken);
        return TypedResults.Ok(BookRules.Recommenders(names));
    }
}
