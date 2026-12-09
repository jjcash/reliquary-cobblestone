using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal sealed partial class LibraryMedia
    {
        public static BitmapSource ReadClipboardImage(IDataObject data)
        {
            Exception imageError = null;
            foreach (var format in new[] { "PNG", "image/png" })
            {
                try
                {
                    // Prefer PNG when a browser supplies both formats so transparent pixels survive.
                    var payload = data?.GetData(format, false);
                    if (payload is byte[] bytes)
                    {
                        using (var stream = new MemoryStream(bytes, false)) return DecodeClipboardStream(stream);
                    }
                    if (payload is Stream encoded) return DecodeClipboardStream(encoded);
                }
                catch (Exception error) when (error is InvalidDataException || error is IOException ||
                    error is FormatException || error is NotSupportedException || error is ArgumentException)
                {
                    imageError = error;
                }
            }

            try
            {
                if (data?.GetData(DataFormats.Bitmap, true) is BitmapSource bitmap)
                    return SnapshotImage(bitmap);
            }
            catch (Exception error) when (error is ArgumentException || error is FormatException ||
                error is NotSupportedException || error is InvalidOperationException)
            {
                imageError = error;
            }
            if (imageError is InvalidDataException)
                throw new InvalidDataException(imageError.Message, imageError);
            if (imageError != null)
                throw new InvalidDataException("The clipboard image could not be decoded. Copy it again or use Choose File.", imageError);
            throw new InvalidDataException("Copy an image to the clipboard, then try Paste Image again.");
        }

        private static BitmapSource DecodeClipboardStream(Stream stream)
        {
            if (stream.CanSeek)
            {
                if (stream.Length > MaxImageBytes) throw new InvalidDataException("The clipboard image is too large.");
                var position = stream.Position;
                try
                {
                    stream.Position = 0;
                    return Decode(stream);
                }
                finally { stream.Position = position; }
            }

            using (var copy = new MemoryStream())
            {
                var buffer = new byte[32 * 1024];
                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (copy.Length + count > MaxImageBytes)
                        throw new InvalidDataException("The clipboard image is too large.");
                    copy.Write(buffer, 0, count);
                }
                copy.Position = 0;
                return Decode(copy);
            }
        }
    }
}
