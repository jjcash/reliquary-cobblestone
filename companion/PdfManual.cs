using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace ReliquaryCobblestone
{
    internal sealed class PdfManual : IDisposable
    {
        private readonly FileStream file;
        private readonly IRandomAccessStream input;
        private readonly PdfDocument document;
        public int Pages => (int)document.PageCount;
        public string Fingerprint { get; }

        private PdfManual(FileStream file, IRandomAccessStream input, PdfDocument document, string fingerprint)
        {
            this.file = file;
            this.input = input;
            this.document = document;
            Fingerprint = fingerprint;
        }

        public static async Task<PdfManual> Open(string path, CancellationToken token)
        {
            var file = File.OpenRead(path);
            IRandomAccessStream input = null;
            try
            {
                string fingerprint;
                using (var hash = SHA256.Create())
                {
                    var buffer = new byte[128 * 1024];
                    int read;
                    while ((read = await file.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                        hash.TransformBlock(buffer, 0, read, null, 0);
                    hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    fingerprint = BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
                }
                file.Position = 0;
                input = file.AsRandomAccessStream();
                var document = await PdfDocument.LoadFromStreamAsync(input).AsTask(token).ConfigureAwait(false);
                if (document.PageCount == 0 || document.PageCount > int.MaxValue)
                    throw new InvalidDataException("The PDF page count is unavailable.");
                return new PdfManual(file, input, document, fingerprint);
            }
            catch
            {
                input?.Dispose();
                file.Dispose();
                throw;
            }
        }

        public async Task<PdfManualPage> Render(int pageNumber, CancellationToken token)
        {
            using (var page = document.GetPage((uint)(pageNumber - 1)))
            using (var rendered = new InMemoryRandomAccessStream())
            {
                var size = page.Size;
                if (!(size.Width > 0) || !(size.Height > 0) || double.IsInfinity(size.Width) || double.IsInfinity(size.Height))
                    throw new InvalidDataException("The PDF page size is unavailable.");
                var options = new PdfPageRenderOptions();
                if (size.Width >= size.Height) options.DestinationWidth = 2400;
                else options.DestinationHeight = 2400;
                await page.RenderToStreamAsync(rendered, options).AsTask(token).ConfigureAwait(false);
                rendered.Seek(0);
                using (var stream = rendered.AsStreamForRead())
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return new PdfManualPage { Image = bitmap, Width = size.Width, Height = size.Height };
                }
            }
        }

        public void Dispose()
        {
            try { input.Dispose(); }
            finally { file.Dispose(); }
        }
    }

    internal sealed class PdfManualPage
    {
        public BitmapSource Image { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }
}
