using System;

namespace EbookArchiver
{
    public class EbookArchiverException : Exception
    {
        public EbookArchiverException()
        {
        }

        public EbookArchiverException(string? message) : base(message)
        {
        }

        public EbookArchiverException(string? message, Exception? innerException) : base(message, innerException)
        {
        }
    }
}
