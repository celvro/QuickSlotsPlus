using System;
using System.IO;

namespace QuickSlotsPlus.Core
{
    /*
     * A user-editable JSON file that is read from disk only when it changes.
     *
     * allowItems.json used to be read and parsed three times for every item picked up, and customLabels.json
     * on every label redraw. Now each call only checks the file's timestamp and size, and the file is parsed
     * again only when those change. Users can still edit either file while the game runs.
     *
     * A missing, empty or all-comment file gives an empty value, never null. A malformed file also gives an
     * empty value, and onError is called once for each version of the file, not on every lookup.
     *
     * This class uses no Unity or game types, so the unit tests can run it.
     */
    public sealed class CachedJsonFile<T> where T : class
    {
        private readonly string path;
        private readonly Func<string, T> parse;
        private readonly Func<T> empty;
        private readonly Action<Exception> onError;

        private bool loaded;
        private bool existed;
        private DateTime lastWrite;
        private long length;
        private T value;

        /// <summary>Number of times the file was actually read from disk. Tests use it to check the cache.</summary>
        public int ReadCount { get; private set; }

        public string Path => path;

        public CachedJsonFile(string path, Func<string, T> parse, Func<T> empty, Action<Exception> onError = null)
        {
            this.path = path ?? throw new ArgumentNullException(nameof(path));
            this.parse = parse ?? throw new ArgumentNullException(nameof(parse));
            this.empty = empty ?? throw new ArgumentNullException(nameof(empty));
            this.onError = onError;
        }

        public T Get()
        {
            var info = new FileInfo(path);
            bool exists = info.Exists;
            DateTime write = exists ? info.LastWriteTimeUtc : default;
            long size = exists ? info.Length : -1;

            if (loaded && exists == existed && write == lastWrite && size == length)
            {
                return value;
            }

            loaded = true;
            existed = exists;
            lastWrite = write;
            length = size;
            value = exists ? Load() : empty();
            return value;
        }

        /// <summary>Forget the cached value so the next Get() reads the file again.</summary>
        public void Invalidate()
        {
            loaded = false;
        }

        private T Load()
        {
            ReadCount++;
            try
            {
                string text = File.ReadAllText(path);
                return string.IsNullOrWhiteSpace(text) ? empty() : parse(text) ?? empty();
            }
            catch (Exception ex) when (ex is Newtonsoft.Json.JsonException || ex is IOException || ex is UnauthorizedAccessException)
            {
                onError?.Invoke(ex);
                return empty();
            }
        }
    }
}
