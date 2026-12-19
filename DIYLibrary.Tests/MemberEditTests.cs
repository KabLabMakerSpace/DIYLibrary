using System.Text.RegularExpressions;
using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Controllers;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests;

public sealed class MemberEditTests
{
    [Fact]
    public async Task Editing_changes_every_field_and_logs_the_edit()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada", "M-1001");

        var result = await Controller(library).Edit(ada.Id, new MemberForm
        {
            Name = "  Ada King  ",
            BadgeBarcode = "kab-77",
            Email = "ada@example.com",
            Phone = "555-0100",
            IsLibrarian = true
        }, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        var saved = (await library.Members.GetByIdAsync(ada.Id))!;
        Assert.Equal("Ada King", saved.Name);
        Assert.Equal("KAB-77", saved.BadgeBarcode);
        Assert.Equal("ada@example.com", saved.Email);
        Assert.Equal("555-0100", saved.Phone);
        Assert.True(saved.IsLibrarian);
        Assert.True(saved.IsActive);
        Assert.Equal(ada.CreatedAt, saved.CreatedAt);
        Assert.Null(await library.Members.GetByBadgeAsync("M-1001"));
    }

    [Fact]
    public async Task Saving_a_member_with_their_own_current_badge_is_not_a_clash()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada", "M-1001");

        var controller = Controller(library);
        var result = await controller.Edit(ada.Id, new MemberForm { Name = "Ada L.", BadgeBarcode = "m-1001" }, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.True(controller.ModelState.IsValid);
        Assert.Equal("Ada L.", (await library.Members.GetByIdAsync(ada.Id))!.Name);
    }

    [Fact]
    public async Task A_badge_that_another_member_has_is_refused()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada", "M-1001");
        await library.AddMemberAsync("Grace", "9000");

        var controller = Controller(library);
        var result = await controller.Edit(ada.Id, new MemberForm { Name = "Ada", BadgeBarcode = "9000" }, CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(MemberForm.BadgeBarcode)));
        Assert.Equal("M-1001", (await library.Members.GetByIdAsync(ada.Id))!.BadgeBarcode);
    }

    [Fact]
    public async Task A_badge_that_matches_a_book_isbn_is_refused()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada", "M-1001");
        await library.AddBookAsync("The Design of Everyday Things", "978-0-465-05065-9");

        var controller = Controller(library);
        var result = await controller.Edit(ada.Id, new MemberForm { Name = "Ada", BadgeBarcode = "9780465050659" }, CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(MemberForm.BadgeBarcode)));
        Assert.Equal("M-1001", (await library.Members.GetByIdAsync(ada.Id))!.BadgeBarcode);
    }

    [Theory]
    [InlineData("two words")]
    [InlineData("   ")]
    public async Task A_badge_with_spaces_or_nothing_is_refused(string badge)
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada", "M-1001");

        var controller = Controller(library);
        var result = await controller.Edit(ada.Id, new MemberForm { Name = "Ada", BadgeBarcode = badge }, CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Equal("M-1001", (await library.Members.GetByIdAsync(ada.Id))!.BadgeBarcode);
    }

    [Fact]
    public async Task The_only_active_librarian_cannot_lose_librarian_access_by_editing()
    {
        using var library = new TestLibrary();
        var grace = await library.AddMemberAsync("Grace", "M-1002", librarian: true);

        var controller = Controller(library);
        var result = await controller.Edit(grace.Id, new MemberForm { Name = "Grace", BadgeBarcode = "M-1002", IsLibrarian = false }, CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(MemberForm.IsLibrarian)));
        Assert.True((await library.Members.GetByIdAsync(grace.Id))!.IsLibrarian);

        await library.AddMemberAsync("Hedy", "M-1003", librarian: true);
        var allowed = await Controller(library).Edit(grace.Id, new MemberForm { Name = "Grace", BadgeBarcode = "M-1002", IsLibrarian = false }, CancellationToken.None);
        Assert.IsType<RedirectToActionResult>(allowed);
        Assert.False((await library.Members.GetByIdAsync(grace.Id))!.IsLibrarian);
    }

    [Fact]
    public async Task An_unknown_member_is_not_found()
    {
        using var library = new TestLibrary();

        Assert.IsType<NotFoundResult>(await Controller(library).Edit(404, CancellationToken.None));
        Assert.IsType<NotFoundResult>(await Controller(library).Edit(404, new MemberForm { Name = "Nobody", BadgeBarcode = "X1" }, CancellationToken.None));
    }

    [Fact]
    public async Task The_edit_form_starts_with_the_saved_values()
    {
        using var library = new TestLibrary();
        var ada = await library.Members.InsertAsync(new Member
        {
            Name = "Ada",
            BadgeBarcode = "m-1001",
            Email = "ada@example.com",
            Phone = "555",
            IsActive = true,
            IsLibrarian = true,
            CreatedAt = DateTimeOffset.UtcNow
        });

        var view = Assert.IsType<ViewResult>(await Controller(library).Edit(ada.Id, CancellationToken.None));
        var form = Assert.IsType<MemberForm>(view.Model);
        Assert.Equal("Ada", form.Name);
        Assert.Equal("M-1001", form.BadgeBarcode);
        Assert.Equal("ada@example.com", form.Email);
        Assert.Equal("555", form.Phone);
        Assert.True(form.IsLibrarian);
    }

    [Fact]
    public void Editing_is_limited_to_librarians()
    {
        var authorize = typeof(MembersController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .Single();
        Assert.Equal(LibraryRoles.Librarian, authorize.Roles);
        Assert.DoesNotContain(
            typeof(MembersController).GetMethods().Where(method => method.Name == nameof(MembersController.Edit)),
            method => method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true).Length > 0);
    }

    private static MembersController Controller(TestLibrary library) =>
        new(library.Members, library.Books, new EventRepository(library.Db), library.Clock, Options.Create(new LibraryOptions()))
        {
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
                new Microsoft.AspNetCore.Http.DefaultHttpContext(),
                new NullTempDataProvider())
        };

    private sealed class NullTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(Microsoft.AspNetCore.Http.HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(Microsoft.AspNetCore.Http.HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}

public sealed class MemberEditPageTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("diylibrary-memberedit-").FullName;
    private readonly EditFactory _factory;

    public MemberEditPageTests() => _factory = new EditFactory(Path.Combine(_root, "library.db"));

    [Fact]
    public async Task A_visitor_who_has_not_scanned_a_librarian_badge_cannot_open_the_edit_page()
    {
        var client = Client();
        var adaId = await AdaIdAsync();

        var page = await client.GetStringAsync($"/Members/Edit/{adaId}");

        Assert.Contains("Scan your librarian badge to continue.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Edit member", page, StringComparison.Ordinal);

        var post = await client.PostAsync($"/Members/Edit/{adaId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Name"] = "Hacked",
            ["BadgeBarcode"] = "HACK"
        }));
        Assert.DoesNotContain("Saved", await post.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var ada = await _factory.Services.GetRequiredService<IMemberRepository>().GetByIdAsync(adaId);
        Assert.Equal(SampleCatalog.AdaName, ada!.Name);
    }

    [Fact]
    public async Task A_librarian_opens_the_edit_link_from_the_list_and_saves_a_change()
    {
        var client = Client();
        var adaId = await AdaIdAsync();
        var start = await client.GetStringAsync("/Kiosk/Checkout");
        var signedIn = await PostAsync(client, "/Kiosk/Scan", start, new() { ["code"] = SampleCatalog.GraceBarcode });
        Assert.Contains("Librarian tools are open.", signedIn, StringComparison.Ordinal);

        var list = await client.GetStringAsync("/Members");
        Assert.Contains($"/Members/Edit/{adaId}", list, StringComparison.Ordinal);

        var form = await client.GetStringAsync($"/Members/Edit/{adaId}");
        Assert.Contains("Edit member", form, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.AdaName, form, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.AdaBarcode, form, StringComparison.Ordinal);

        // Saving with the unchanged badge must not trip on the member's own barcode.
        var same = await PostAsync(client, $"/Members/Edit/{adaId}", form, new()
        {
            ["Name"] = "Ada Byron",
            ["BadgeBarcode"] = SampleCatalog.AdaBarcode,
            ["Email"] = "ada@example.com"
        });
        Assert.Contains("Saved Ada Byron.", same, StringComparison.Ordinal);

        // Taking Grace's badge is refused and the page explains why.
        var clash = await PostAsync(client, $"/Members/Edit/{adaId}", form, new()
        {
            ["Name"] = "Ada Byron",
            ["BadgeBarcode"] = SampleCatalog.GraceBarcode
        });
        Assert.Contains("already registered", clash, StringComparison.Ordinal);

        // A new badge without the M- prefix is accepted.
        var renamed = await PostAsync(client, $"/Members/Edit/{adaId}", form, new()
        {
            ["Name"] = "Ada Byron",
            ["BadgeBarcode"] = "1234567"
        });
        Assert.Contains("Saved Ada Byron.", renamed, StringComparison.Ordinal);

        var ada = (await _factory.Services.GetRequiredService<IMemberRepository>().GetByIdAsync(adaId))!;
        Assert.Equal("Ada Byron", ada.Name);
        Assert.Equal("1234567", ada.BadgeBarcode);
    }

    private async Task<long> AdaIdAsync()
    {
        // Creating a client starts the host, which runs the migrations and the sample seeder.
        using var warm = _factory.CreateClient();
        await warm.GetAsync("/");
        var ada = await _factory.Services.GetRequiredService<IMemberRepository>().GetByBadgeAsync(SampleCatalog.AdaBarcode);
        return ada!.Id;
    }

    private HttpClient Client() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true, HandleCookies = true });

    private static async Task<string> PostAsync(HttpClient client, string path, string page, Dictionary<string, string> fields)
    {
        var match = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        if (!match.Success)
        {
            match = Regex.Match(page, "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"");
        }

        Assert.True(match.Success, "Antiforgery token was missing from the page.");
        fields["__RequestVerificationToken"] = match.Groups[1].Value;
        var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        return await response.Content.ReadAsStringAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class EditFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath;

        public EditFactory(string databasePath) => _databasePath = databasePath;

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Library:DatabasePath", _databasePath);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Library:DatabasePath"] = _databasePath
                });
            });
        }
    }
}
