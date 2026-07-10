using System;
using System.IO;
using System.Text;

namespace NSWrapper
{
    public class ServiceLogger : IDisposable
    {
        private readonly string _baseFilePath;
        private readonly bool _rotateFiles;
        private readonly bool _rotateWhileRunning;
        private readonly long _maxBytes;
        private readonly int _maxSeconds;
        private readonly ILogger _logger; // Optional, for debugging

        private StreamWriter _writer;
        private DateTime _fileCreationTime;
        private int _currentFileIndex = 1;
        private string _currentActualPath;
        private readonly object _lockObject = new object();

        public ServiceLogger(string basePath, bool rotateFiles, bool rotateWhileRunning,
                             long maxBytes, int maxSeconds, ILogger logger = null)
        {
            _baseFilePath = basePath;
            _rotateFiles = rotateFiles;
            _rotateWhileRunning = rotateWhileRunning;
            _maxBytes = maxBytes;
            _maxSeconds = maxSeconds;
            _logger = logger; // optional

            InitializeStartupFile();
        }

        private void InitializeStartupFile()
        {
            _currentFileIndex = 1;
            _currentActualPath = FindNextAvailableFilePath(ref _currentFileIndex);
            OpenStream();
        }

        private string FindNextAvailableFilePath(ref int index)
        {
            string directory = Path.GetDirectoryName(_baseFilePath) ?? AppDomain.CurrentDomain.BaseDirectory;
            string filenameOnly = Path.GetFileNameWithoutExtension(_baseFilePath);
            string extension = Path.GetExtension(_baseFilePath);

            while (true)
            {
                string candidatePath = index == 1
                    ? _baseFilePath
                    : Path.Combine(directory, $"{filenameOnly}_{index}{extension}");

                if (!File.Exists(candidatePath))
                {
                    return candidatePath;
                }

                // If rotation is enabled and this file is already full, skip it
                if (_rotateFiles && _maxBytes > 0)
                {
                    var fi = new FileInfo(candidatePath);
                    if (fi.Length >= _maxBytes)
                    {
                        index++;
                        continue;
                    }
                }

                // Found an existing file with room, or rotation is disabled
                return candidatePath;
            }
        }

        private void RotateToNextFile()
        {
            _writer?.Dispose();

            // Start from the next index and find a usable file
            int newIndex = _currentFileIndex + 1;
            string newPath = FindNextAvailableFilePath(ref newIndex);
            _currentFileIndex = newIndex;
            _currentActualPath = newPath;

            _logger?.LogDebug("Rotating log file to: {Path}", newPath);
            OpenStream();
        }

        private void OpenStream()
        {
            string dir = Path.GetDirectoryName(_currentActualPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            _writer = new StreamWriter(new FileStream(_currentActualPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
            _writer.AutoFlush = true;

            var fi = new FileInfo(_currentActualPath);
            _fileCreationTime = fi.Exists ? fi.CreationTime : DateTime.Now;
        }

        public void WriteLine(string text)
        {
            if (text == null) return;

            lock (_lockObject)
            {
                if (_writer == null) return;

                // Runtime rotation check
                if (_rotateFiles && _rotateWhileRunning)
                {
                    bool shouldRotate = false;

                    // Size check
                    if (_maxBytes > 0)
                    {
                        _writer.Flush();
                        if (_writer.BaseStream.Length >= _maxBytes)
                            shouldRotate = true;
                    }

                    // Time check
                    if (!shouldRotate && _maxSeconds > 0)
                    {
                        if ((DateTime.Now - _fileCreationTime).TotalSeconds >= _maxSeconds)
                            shouldRotate = true;
                    }

                    if (shouldRotate)
                    {
                        RotateToNextFile();
                    }
                }

                _writer?.WriteLine(text);
            }
        }

        public void Dispose()
        {
            lock (_lockObject)
            {
                _writer?.Dispose();
                _writer = null;
            }
        }
    }
}