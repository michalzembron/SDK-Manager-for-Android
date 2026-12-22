using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace SdkManagerForAndroid.Models;

public sealed record SdkArchiveInfo(string PackagePath, string Url, long SizeBytes, string Sha1);

/// <summary>Reads Google's repository catalog: download URLs, sizes and checksums.</summary>
public static class SdkCatalogService
{
    private const string RepositoryBaseUrl = "https://dl.google.com/android/repository/";
    private const string CatalogFile = "repository2-3.xml";

    public static HttpClient CreateHttpClient(SdkToolOptions options)
    {
        options.ValidateProxy();
        var handler = new HttpClientHandler();
        if (options.HasProxy)
        {
            var scheme = options.ProxyType == "socks" ? "socks5" : "http";
            handler.Proxy = new WebProxy(new UriBuilder(scheme, options.ProxyHost, options.ProxyPort).Uri);
            handler.UseProxy = true;
        }

        return new HttpClient(handler);
    }

    public static async Task<Dictionary<string, SdkArchiveInfo>> LoadArchivesAsync(
        SdkToolOptions options,
        CancellationToken cancellationToken)
    {
        using var client = CreateHttpClient(options);
        var xml = await client.GetStringAsync(RepositoryBaseUrl + CatalogFile, cancellationToken);
        return ParseArchives(xml, "windows");
    }

    public static Dictionary<string, SdkArchiveInfo> ParseArchives(string xml, string hostOs)
    {
        var result = new Dictionary<string, SdkArchiveInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var package in XDocument.Parse(xml).Descendants("remotePackage"))
        {
            var path = (string?)package.Attribute("path");
            if (string.IsNullOrEmpty(path) || result.ContainsKey(path)) continue;

            var archive = package.Descendants("archive").FirstOrDefault(a => (string?)a.Element("host-os") == hostOs)
                          ?? package.Descendants("archive").FirstOrDefault(a => a.Element("host-os") == null);

            var complete = archive?.Element("complete");
            var url = (string?)complete?.Element("url");
            if (complete == null || string.IsNullOrEmpty(url)) continue;

            result[path] = new SdkArchiveInfo(
                path,
                url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : RepositoryBaseUrl + url,
                (long?)complete.Element("size") ?? 0,
                (string?)complete.Element("checksum") ?? string.Empty);
        }

        return result;
    }

    public static async Task DownloadVerifiedAsync(
        SdkArchiveInfo archive,
        string destinationPath,
        SdkToolOptions options,
        Action<double>? progressCallback,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(archive.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("SDK downloads require an HTTPS URL.");
        if (string.IsNullOrEmpty(archive.Sha1))
            throw new InvalidDataException($"The catalog has no checksum for {archive.PackagePath}.");

        using var client = CreateHttpClient(options);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? archive.SizeBytes;
        await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);

        var buffer = new byte[81920];
        var totalReadBytes = 0L;
        int read;

        while ((read = await contentStream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            hash.AppendData(buffer, 0, read);
            totalReadBytes += read;

            if (totalBytes > 0)
                progressCallback?.Invoke((double)totalReadBytes / totalBytes);
        }

        var actual = Convert.ToHexString(hash.GetHashAndReset());
        if (!actual.Equals(archive.Sha1, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Checksum mismatch for {archive.PackagePath}: expected {archive.Sha1}, got {actual}.");
    }
}
