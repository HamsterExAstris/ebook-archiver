using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EbookArchiver.Models;
using Microsoft.Graph;
using Microsoft.Graph.Drives.Item.Items.Item.CreateUploadSession;
using Microsoft.Graph.Models;

namespace EbookArchiver.OneDrive
{
    public class BookService
    {
        private readonly GraphServiceClient _graphClient;

        public BookService(IGraphServiceClientFactory graphServiceClientFactory) => _graphClient = graphServiceClientFactory.GetGraphClientForScopes(GraphConstants.FilesReadWriteAppFolder);

        private async Task<Microsoft.Graph.Drives.Item.Items.Item.DriveItemItemRequestBuilder> GetAppRootAsync()
        {
            Drive drive = await _graphClient.Me.Drive.GetAsync()
                ?? throw new InvalidOperationException("User's OneDrive not found.");
            return GetAppRoot(drive);
        }

        private Microsoft.Graph.Drives.Item.Items.Item.DriveItemItemRequestBuilder GetAppRoot(Drive drive)
        {
            return _graphClient.Drives[drive.Id].Items["approot"];
        }

        public async Task InitiializeAccessAsync() => await (await GetAppRootAsync())
            .GetAsync();

        public async Task<IDictionary<string, string>> GetJNovelClubEbooksAsync()
        {
            Drive drive = await _graphClient.Me.Drive.GetAsync()
                ?? throw new InvalidOperationException("User's OneDrive not found.");
            DriveItemCollectionResponse? rootItems = await GetAppRoot(drive)
                .Children
                .GetAsync();
            DriveItem? uploads = rootItems?.Value?.FirstOrDefault(i => "upload".Equals(i.Name, StringComparison.OrdinalIgnoreCase));
            if (uploads != null)
            {
                var uploadItems = await _graphClient
                    .Drives[drive.Id]
                    .Items[uploads.Id]
                    .Children
                    .GetAsync();
                var jnc = uploadItems?.Value?.FirstOrDefault(i => "J-Novel Club".Equals(i.Name, StringComparison.OrdinalIgnoreCase));
                if (jnc != null)
                {
                    var jncItems = await _graphClient
                        .Drives[drive.Id]
                        .Items[jnc.Id]
                        .Children
                        .GetAsync();
                    return jncItems?.Value?.ToDictionary(k => k.Name ?? string.Empty, v => v.Id ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                        ?? new Dictionary<string, string>();
                }
            }
            return new Dictionary<string, string>();
        }

        public async Task LinkEbookAsync(Ebook ebook, string? original, string? drmFree)
        {
            if (ebook.Book == null)
            {
                throw new ArgumentException("Book property must be populated.", nameof(ebook));
            }

            await UpdateBookPathAsync(ebook.Book, true);

            if (original != null)
            {
                (ebook.EbookFileId, ebook.FileName) = await MoveFileAsync(ebook.Book.FolderId, original, ebook.EbookFileId);
            }

            if (drmFree != null)
            {
                // Not worrying about collisions. This upload should fail if they collide and they need to be handled manually.
                (ebook.DrmStrippedFileId, ebook.DrmStrippedFileName) = await MoveFileAsync(ebook.Book.FolderId, drmFree, ebook.DrmStrippedFileId);
            }
        }

        public async Task UpdateAuthorPathAsync(Author author)
        {
            string? folderName = ReplaceFileSystemUnlikedCharacters(author.DisplayName);

            Drive drive = await _graphClient.Me.Drive.GetAsync()
                ?? throw new InvalidOperationException("User's OneDrive not found.");

            // Create or rename the folder for the author.
            if (author.FolderId == null)
            {
                DriveItem? uploadSession = await GetAppRoot(drive)
                    .Children
                    .PostAsync(new DriveItem
                    {
                        Name = folderName,
                        Folder = new Folder()
                    });

                author.FolderId = uploadSession?.Id;
            }
            else
            {
                // See if we need to rename it.
                DriveItem? item = await _graphClient
                    .Drives[drive.Id]
                    .Items[author.FolderId]
                    .GetAsync();
                if (item != null && item.Name != folderName)
                {
                    item.Name = folderName;
                    await _graphClient
                        .Drives[drive.Id]
                        .Items[item.Id]
                        .PatchAsync(item);
                }
            }
        }

        public async Task UpdateBookPathAsync(Book book, bool createFolder = false)
        {
            // Create or update the folder for the author.
            if (book.Author == null)
            {
                throw new ArgumentException("Author navigation property must be populated.", nameof(book));
            }
            await UpdateAuthorPathAsync(book.Author);

            string? folderName = ReplaceFileSystemUnlikedCharacters(book.FolderName);

            Drive drive = await _graphClient.Me.Drive.GetAsync()
                ?? throw new InvalidOperationException("User's OneDrive not found.");

            // Create or update the folder for the book.
            if (book.FolderId == null)
            {
                if (createFolder)
                {
                    DriveItem? uploadSession = await _graphClient
                        .Drives[drive.Id]
                        .Items[book.Author.FolderId]
                        .Children
                        .PostAsync(new DriveItem
                        {
                            Name = folderName,
                            Folder = new Folder()
                        });

                    book.FolderId = uploadSession?.Id;
                }
            }
            else
            {
                // See if we need to rename it or reparent it.
                var item = new DriveItem
                {
                    Id = book.FolderId,
                    OdataType = null
                };
                DriveItem? existingItem = await _graphClient
                    .Drives[drive.Id]
                    .Items[book.FolderId]
                    .GetAsync();
                bool anyChanges = false;
                if (existingItem?.Name != folderName)
                {
                    item.Name = folderName;
                    anyChanges = true;
                }
                if (existingItem?.ParentReference?.Id != book.Author.FolderId)
                {
                    item.ParentReference = new ItemReference
                    {
                        Id = book.Author.FolderId
                    };
                    anyChanges = true;
                }
                if (anyChanges)
                {
                    await _graphClient
                        .Drives[drive.Id]
                        .Items[item.Id]
                        .PatchAsync(item);
                }
            }
        }

        public async Task UploadEbookAsync(Ebook ebook, Stream? original, Stream? drmFree)
        {
            if (ebook.Book == null)
            {
                throw new ArgumentException("Book property must be populated.", nameof(ebook));
            }

            await UpdateBookPathAsync(ebook.Book, true);

            if (original != null)
            {
                ebook.EbookFileId = await PutFileAsync(ebook.Book.FolderId, ebook.FileName, original);
            }

            if (drmFree != null)
            {
                string? fileName = (ebook.DrmStrippedFileName == ebook.FileName)
                    ? Path.GetFileNameWithoutExtension(ebook.DrmStrippedFileName)
                        + "_dedrm"
                        + Path.GetExtension(ebook.DrmStrippedFileName)
                    : ebook.DrmStrippedFileName;

                ebook.DrmStrippedFileId = await PutFileAsync(ebook.Book.FolderId, fileName, drmFree);
            }
        }

        private async Task<(string?, string?)> MoveFileAsync(string? folderId, string source, string? oldItemId)
        {
            Drive drive = await _graphClient.Me.Drive.GetAsync()
                ?? throw new InvalidOperationException("User's OneDrive not found.");

            // Remove existing file if name doesn't match.
            if (oldItemId != null)
            {
                DriveItem? sourceItem = await _graphClient.Drives[drive.Id]
                    .Items[source]
                    .GetAsync();
                DriveItem? existingItem = await _graphClient.Drives[drive.Id]
                    .Items[oldItemId]
                    .GetAsync();
                if (existingItem != null && sourceItem?.Name != existingItem.Name)
                {
                    await _graphClient.Drives[drive.Id]
                        .Items[oldItemId]
                        .DeleteAsync();
                }
            }

            var moveItem = new DriveItem
            {
                Id = source,
                ParentReference = new ItemReference
                {
                    Id = folderId
                }
            };

            DriveItem? response = await _graphClient.Drives[drive.Id]
                .Items[source]
                .PatchAsync(moveItem);

            return (response != null)
                ? (response.Id, response.Name)
                : throw new EbookArchiverException("Error moving file");
        }

        private async Task<string?> PutFileAsync(string? folderId, string? fileName, Stream fileContents)
        {
            Drive drive = await _graphClient.Me.Drive.GetAsync()
                ?? throw new InvalidOperationException("User's OneDrive not found.");

            // Use properties to specify the conflict behavior
            // in this case, replace
            var body = new CreateUploadSessionPostRequestBody
            {
                AdditionalData = new Dictionary<string, object>
                {
                    { "@microsoft.graph.conflictBehavior", "replace" }
                }
            };

            // POST /me/drive/items/folderId:/fileName:/createUploadSession
            UploadSession? uploadSession = await _graphClient
                .Drives[drive.Id]
                .Items[folderId]
                .ItemWithPath(fileName)
                .CreateUploadSession
                .PostAsync(body);

            // Max slice size must be a multiple of 320 KiB
            // This amount of bytes will be uploaded each iteration
            int maxSliceSize = 320 * 1024;
            var fileUploadTask =
                new LargeFileUploadTask<DriveItem>(uploadSession, fileContents, maxSliceSize);

            // Start the upload
            UploadResult<DriveItem>? uploadResult = await fileUploadTask.UploadAsync();

            return uploadResult.UploadSucceeded
                ? uploadResult.ItemResponse.Id
                : throw new EbookArchiverException("Error uploading file.");
        }

        /// <summary>
        /// Handle characters not liked by host file systems (breaks Dropbox
        /// sync with desktop app).
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        private static string ReplaceFileSystemUnlikedCharacters(string input)
        {
            // OneDrive: Names cannot begin or end with spaces.
            input = input.Trim();

            // OneDrive and Windows: Names cannot have these chracters.
            input = input.Replace('*', '-');
            input = input.Replace('\"', '\'');
            input = input.Replace(':', '-');
            input = input.Replace('<', '(');
            input = input.Replace('>', ')');
            input = input.Replace('?', '_');
            input = input.Replace('/', '-');
            input = input.Replace('\\', '-');
            input = input.Replace('|', '-');

            // Windows: Directory name cannot end with a period.
            if (input.EndsWith(".", StringComparison.OrdinalIgnoreCase))
            {
                input += "_";
            }

            return input;
        }

        public async Task<Stream> DownloadEbookAsync(string fileId)
        {
            Drive drive = await _graphClient.Me.Drive.GetAsync()
                ?? throw new InvalidOperationException("User's OneDrive not found.");
            return await _graphClient
                .Drives[drive.Id]
                .Items[fileId]
                .Content
                .GetAsync()
                ?? throw new ArgumentException("File not found in OneDrive", nameof(fileId));
        }
    }
}
