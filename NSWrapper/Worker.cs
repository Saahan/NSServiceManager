using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NSWrapper
{
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private Process _process;
        private string _targetExe;
        private string _targetArgs;
        private string _serviceName;
        private string _jsonPath;
        private bool _isStopping = false;

        private ServiceLogger _outputLogger;
        private ServiceLogger _errorLogger;

        public Worker(ILogger<Worker> logger)
        {
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var args = Environment.GetCommandLineArgs();
            _targetExe = GetArgValue(args, "--target");
            _targetArgs = GetArgValue(args, "--args");
            _serviceName = GetArgValue(args, "--servicename");
            _jsonPath = GetArgValue(args, "--json");

            if (string.IsNullOrEmpty(_targetExe))
            {
                _logger.LogError("No target executable specified. Use --target <path>.");
                return;
            }

            if (string.IsNullOrEmpty(_serviceName))
            {
                _serviceName = "UnknownService";
            }

            _logger.LogInformation("Wrapper starting for Service: {serviceName}. Target: {exe} {args}", _serviceName, _targetExe, _targetArgs);

            while (!stoppingToken.IsCancellationRequested && !_isStopping)
            {
                try
                {
                    StartProcess();

                    await Task.Run(() =>
                    {
                        if (_process != null && !_process.HasExited)
                        {
                            _process.WaitForExit();
                        }
                    }, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Critical Exception caught inside wrapper execution loop.");
                }
                finally
                {
                    CleanupLoggers();
                }

                if (!stoppingToken.IsCancellationRequested && !_isStopping)
                {
                    _logger.LogWarning("Target process exited unexpectedly. Restarting in 2 seconds...");
                    try
                    {
                        await Task.Delay(2000, stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }

        private void StartProcess()
        {
            string baseDefaultDir = AppDomain.CurrentDomain.BaseDirectory;

            bool rotateFiles = false;
            bool rotateWhileRunning = false;
            long rotateBytes = 0;
            int rotateSeconds = 0;

            string explicitOutFolder = null;
            string explicitErrFolder = null;

            string jsonFileToRead = !string.IsNullOrEmpty(_jsonPath) ? _jsonPath : Path.Combine(baseDefaultDir, "services.json");

            if (File.Exists(jsonFileToRead))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(jsonFileToRead));
                    foreach (var svc in doc.RootElement.EnumerateArray())
                    {
                        if (svc.TryGetProperty("ServiceName", out var nameProp) &&
                            nameProp.GetString().Equals(_serviceName, StringComparison.OrdinalIgnoreCase))
                        {
                            explicitOutFolder = GetJsonString(svc, "OutputLogFile");
                            explicitErrFolder = GetJsonString(svc, "ErrorLogFile");

                            rotateFiles = GetJsonBool(svc, "RotateFiles");
                            rotateWhileRunning = GetJsonBool(svc, "RotateWhileRunning");

                            rotateBytes = GetJsonLong(svc, "RotateBytes");
                            rotateSeconds = GetJsonInt(svc, "RotateSeconds");

                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError("Failed to read JSON file at {path}: {err}", jsonFileToRead, ex.Message);
                }
            }

            string dateStamp = DateTime.Now.ToString("dd-MM-yy");

            // 🛠️ VALIDATION MATRIX: Stream routing activation is dependent entirely on path presence.
            bool useOutLogging = !string.IsNullOrWhiteSpace(explicitOutFolder);
            bool useErrLogging = !string.IsNullOrWhiteSpace(explicitErrFolder);

            var psi = new ProcessStartInfo
            {
                FileName = _targetExe,
                Arguments = _targetArgs,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(_targetExe),
                RedirectStandardOutput = useOutLogging,
                RedirectStandardError = useErrLogging
            };

            _process = new Process { StartInfo = psi, EnableRaisingEvents = true };

            CleanupLoggers();

            if (useOutLogging)
            {
                string outputLogPath = ResolveLogFolderToPath(explicitOutFolder, $"{_serviceName}_{dateStamp}.log");
                if (outputLogPath != null)
                {
                    _outputLogger = new ServiceLogger(outputLogPath, rotateFiles, rotateWhileRunning, rotateBytes, rotateSeconds);
                    _process.OutputDataReceived += (s, e) => { if (e.Data != null) _outputLogger?.WriteLine(e.Data); };
                }
            }

            if (useErrLogging)
            {
                string errorLogPath = ResolveLogFolderToPath(explicitErrFolder, $"{_serviceName}_{dateStamp}_Err.log");
                if (errorLogPath != null)
                {
                    _errorLogger = new ServiceLogger(errorLogPath, rotateFiles, rotateWhileRunning, rotateBytes, rotateSeconds);
                    _process.ErrorDataReceived += (s, e) => { if (e.Data != null) _errorLogger?.WriteLine(e.Data); };
                }
            }

            _process.Start();

            if (useOutLogging) _process.BeginOutputReadLine();
            if (useErrLogging) _process.BeginErrorReadLine();

            _logger.LogInformation("Target process initialized. PID: {pid}. Output Redirected: {outLog}, Error Redirected: {errLog}", _process.Id, useOutLogging, useErrLogging);
        }

        private string ResolveLogFolderToPath(string targetFolder, string fileName)
        {
            try
            {
                if (!Directory.Exists(targetFolder))
                {
                    Directory.CreateDirectory(targetFolder);
                }
                return Path.Combine(targetFolder, fileName);
            }
            catch (Exception ex)
            {
                _logger.LogError("Failed to map log folder destination directory '{folder}': {msg}.", targetFolder, ex.Message);
                return null;
            }
        }

        #region Extractor Utilities
        private string GetJsonString(JsonElement element, string propName) =>
            element.TryGetProperty(propName, out var prop) && prop.ValueKind != JsonValueKind.Null ? prop.GetString() : null;

        private bool GetJsonBool(JsonElement element, string propName) =>
            element.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.True;

        private long GetJsonLong(JsonElement element, string propName)
        {
            if (!element.TryGetProperty(propName, out var prop)) return 0;
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out long val)) return val;
            long.TryParse(prop.ToString(), out long fallback);
            return fallback;
        }

        private int GetJsonInt(JsonElement element, string propName)
        {
            if (!element.TryGetProperty(propName, out var prop)) return 0;
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int val)) return val;
            int.TryParse(prop.ToString(), out int fallback);
            return fallback;
        }
        #endregion

        private void CleanupLoggers()
        {
            try { _outputLogger?.Dispose(); } catch { } finally { _outputLogger = null; }
            try { _errorLogger?.Dispose(); } catch { } finally { _errorLogger = null; }
        }

        private string GetArgValue(string[] args, string key)
        {
            var index = Array.IndexOf(args, key);
            if (index >= 0 && index < args.Length - 1)
                return args[index + 1];
            return string.Empty;
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Wrapper stopping...");
            _isStopping = true;

            if (_process != null && !_process.HasExited)
            {
                try { _process.Kill(entireProcessTree: true); } catch { }
            }

            CleanupLoggers();
            await base.StopAsync(cancellationToken);
        }
    }
}