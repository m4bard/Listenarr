/*
 * Listenarr - Audiobook Management System
 * Copyright (C) 2024-2026 Listenarr Contributors
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published
 * by the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <https://www.gnu.org/licenses/>.
 */
using System.Security.Cryptography;
using Listenarr.Tests.Common;

namespace Listenarr.Tests.Features.Infrastructure.FileSystem;

/// <summary>
/// A completed download reached through a symlinked directory outside every root is imported by
/// HardlinkCopy, exactly as when it is reported at its real path.
/// </summary>
/// <remarks>
/// The source capability gate already resolves such a link. The publication plan used to probe
/// the source's filesystem type with a no-follow walk of the path as spelled, which the link
/// refused, so the plan fell back to the path-only compatibility copy. That route refuses any
/// endpoint reached through a link, and every file was blocked with "The compatibility
/// publication endpoints could not be locked safely", leaving the book folder empty.
/// </remarks>
[Trait("Area", "FileSystem")]
[Trait("Name", "FileMoverLinkedSourceHardlinkCopyTests")]
[Trait("Category", "PublicationCapability")]
public sealed class FileMoverLinkedSourceHardlinkCopyTests : BaseTests
{
    private const string Content = "linked source hardlink copy known answer";

    [DirectoryLinkTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Scenario", "A HardlinkCopy publishes a source reached through a link outside every root")]
    public async Task HardlinkCopy_SourceThroughLinkOutsideEveryRoot_PublishesIdenticalContent(bool throughLink)
    {
        var temp = FileService.GetTempDirectory("linked-source-hardlink-copy");
        var realDownloads = Directory.CreateDirectory(Path.Join(temp, "cache", "downloads", "Torrent")).FullName;
        var realFile = Path.Join(realDownloads, "book.m4b");
        await File.WriteAllTextAsync(realFile, Content);
        var storage = Directory.CreateDirectory(Path.Join(temp, "storage")).FullName;
        Directory.CreateSymbolicLink(Path.Join(storage, "downloads"), Path.Join(temp, "cache", "downloads"));
        var library = Path.Join(storage, "library");
        await AddAuthorizedRootAsync(library, "Library root");
        var source = throughLink ? Path.Join(storage, "downloads", "Torrent", "book.m4b") : realFile;
        var destination = Path.Join(library, "Author", "Book", "book.m4b");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        var capability = await _provider.GetRequiredService<IFilePublicationSourceCapability>()
            .CheckAsync(source);
        Assert.True(capability.IsSupported, capability.Reason);
        var plan = await _provider.GetRequiredService<IFilePublicationCapabilityResolver>()
            .ResolveAsync(FileAction.HardlinkCopy, source, destination, capability.SourceProof!.Value);
        var preparation = await _provider.GetRequiredService<IFileMover>()
            .PrepareActionForRegistrationDetailedAsync(
                plan,
                source,
                destination,
                Guid.NewGuid(),
                expectedRegisteredPhysicalObjectIdentity: null,
                capability.SourceProof.Value);
        using var lease = preparation.RegistrationLease;

        Assert.True(
            preparation.Outcome == FilePublicationOutcome.Success,
            $"{preparation.Outcome} {preparation.ReasonCode}: {preparation.Message} (plan {plan.Mode} {plan.ReasonCode})");
        Assert.True(File.Exists(destination), "the destination was not published");
        Assert.Equal(Sha256Of(realFile), Sha256Of(destination));
        Assert.Equal(Content, await File.ReadAllTextAsync(realFile));
    }

    private static string Sha256Of(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
