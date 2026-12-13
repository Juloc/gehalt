using Base.Core;
using Base.Web.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Gehalt.Tests;

/// <summary>
/// The save of a file the server has (the stopgap for the base's <c>Files.SaveAsync</c>): the file ends up as a file of THE person with its bytes in place, the observers hear of it, and a refusal (too large, no space left, too many) leaves neither a row nor a byte.
/// </summary>
public class ServerFileSaveTests(PaperlessApp app) : IClassFixture<PaperlessApp>
{
    private static byte[] Pdf(int size)
    {
        var bytes = new byte[size];
        Array.Fill(bytes, (byte)'x');
        "%PDF-1.7 made-up payslip"u8.CopyTo(bytes);
        return bytes;
    }

    private ServerFileSave Save => app.Kit.App.Services.GetRequiredService<ServerFileSave>();

    private Task SetAsync(string key, string value) => app.Kit.App.Services.GetRequiredService<SettingsStore>().SetInstanceAsync(key, value);

    private Task<string?> CountAsync(Guid person) => app.Kit.ScalarTextAsync("select count(*) from files where user_id = $1", person);

    [Fact]
    public async Task A_file_is_kept_for_the_person_with_its_bytes_its_type_from_its_first_bytes_and_every_observer_told()
    {
        var anna = await app.PersonAsync("Anna Save");
        var ben = await app.PersonAsync("Ben Save");
        var bytes = Pdf(5000);

        var saved = await Save.SaveAsync(anna.Id, "gehaltdoc:paperless", "../Lohn 05.pdf", bytes, default);

        Assert.True(saved.Ok, saved.Error?.Code);
        Assert.Equal((anna.Id, "gehaltdoc:paperless", "application/pdf", 5000L), (saved.Value.UserId, saved.Value.OwnerKey, saved.Value.MediaType, saved.Value.Size));
        Assert.DoesNotContain("..", saved.Value.Name);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(app.DataFolder, "files", saved.Value.Id.ToString("N")[..2], saved.Value.Id.ToString("N")[2..4], saved.Value.Id.ToString("N"))));
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(), await app.Kit.ScalarTextAsync("select encode(sha256, 'hex') from files where id = $1", saved.Value.Id));
        Assert.Contains(app.Stored.Stored, n => n.Id == saved.Value.Id && n.User == anna.Id && n.OwnerKey == "gehaltdoc:paperless");
        // the file is hers alone
        Assert.Equal("1", await CountAsync(anna.Id));
        Assert.Equal("0", await CountAsync(ben.Id));
    }

    [Fact]
    public async Task Nothing_is_kept_for_empty_bytes_or_a_bad_owner_key()
    {
        var anna = await app.PersonAsync("Anna Empty");
        var before = app.FilesOnDisk();

        Assert.Equal(ServerFileSave.Empty, (await Save.SaveAsync(anna.Id, "gehaltdoc:paperless", "a.pdf", Array.Empty<byte>(), default)).Error!.Code);
        Assert.Equal("invalid", (await Save.SaveAsync(anna.Id, "../etc:passwd", "a.pdf", Pdf(100), default)).Error!.Code);

        Assert.Equal(before, app.FilesOnDisk());
        Assert.Equal("0", await CountAsync(anna.Id));
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused_before_a_byte_is_written()
    {
        await SetAsync("files.max_mb", "1");
        var anna = await app.PersonAsync("Anna Large");
        var before = app.FilesOnDisk();

        var refused = await Save.SaveAsync(anna.Id, "gehaltdoc:paperless", "big.pdf", Pdf(1024 * 1024 + 1), default);
        var fits = await Save.SaveAsync(anna.Id, "gehaltdoc:paperless", "fits.pdf", Pdf(1024 * 1024), default);

        Assert.Equal((ErrorKind.TooLarge, ServerFileSave.TooLarge), (refused.Error!.Kind, refused.Error.Code));
        Assert.True(fits.Ok, fits.Error?.Code);
        Assert.Equal(before + 1, app.FilesOnDisk());
        Assert.Equal("1", await CountAsync(anna.Id));
    }

    [Fact]
    public async Task When_the_space_is_used_up_the_file_is_refused_and_its_bytes_are_removed_again()
    {
        await SetAsync("files.max_mb", "1");
        await SetAsync("files.quota_mb", "1");
        var anna = await app.PersonAsync("Anna Quota");
        var ben = await app.PersonAsync("Ben Quota");
        Assert.True((await Save.SaveAsync(anna.Id, "gehaltdoc:paperless", "one.pdf", Pdf(700 * 1024), default)).Ok);
        var before = app.FilesOnDisk();

        var refused = await Save.SaveAsync(anna.Id, "gehaltdoc:paperless", "two.pdf", Pdf(700 * 1024), default);
        var others = await Save.SaveAsync(ben.Id, "gehaltdoc:paperless", "bens.pdf", Pdf(700 * 1024), default);

        Assert.Equal((ErrorKind.Conflict, "files.quota"), (refused.Error!.Kind, refused.Error.Code));
        Assert.Equal(before + 1, app.FilesOnDisk());       // only Ben's file is new: nothing of the refused one stayed, in place or in the temporary folder
        Assert.True(others.Ok, "the space of one person is not the space of another");
        Assert.Equal("1", await CountAsync(anna.Id));
        Assert.Equal(2, app.Stored.Stored.Count(n => n.User == anna.Id || n.User == ben.Id));
    }
}
