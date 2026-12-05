using Conex360.Application.Identity;

namespace Conex360.Infrastructure.Identity;

public sealed class ProductImageStore(StorageSettings settings)
{
    private string ImagePath(ulong tenant, ulong company, ulong item)
    {
        if (string.IsNullOrWhiteSpace(settings.LogoDirectory))
            throw new AppFailure(503, "STORAGE_UNAVAILABLE", "Product image storage is unavailable.");
        return Path.Combine(Path.GetFullPath(settings.LogoDirectory), "product-images",
            FormattableString.Invariant($"{tenant}"), FormattableString.Invariant($"{company}"),
            FormattableString.Invariant($"{item}.png"));
    }

    public async Task SaveAsync(ulong tenant, ulong company, ulong item, Stream input, CancellationToken ct)
    {
        byte[] bytes;
        try { bytes = await LogoStore.ReadAndSanitizeAsync(input, ct); }
        catch (AppFailure e) when (e.Code == "INVALID_LOGO")
        {
            throw new AppFailure(400, "INVALID_PRODUCT_IMAGE", "Upload a complete PNG or JPEG up to 2 MiB and 2048 × 2048 pixels.");
        }

        var path = ImagePath(tenant, company, item);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public Stream? Open(ulong tenant, ulong company, ulong item)
    {
        try
        {
            return new FileStream(ImagePath(tenant, company, item), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 8192, useAsync: true);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
