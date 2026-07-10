using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows.Input;

public class ServiceInfo : INotifyPropertyChanged
{
    public string ExecutablePath { get; set; }
    public string ServiceName { get; set; }
    public string DisplayName { get; set; }
    public string StartupDirectory { get; set; }
    public string Arguments { get; set; }
    public string Description { get; set; }

    // Log file paths
    public string OutputLogFile { get; set; }
    public string ErrorLogFile { get; set; }

    // Rotation options
    public bool RotateFiles { get; set; }
    public bool RotateWhileRunning { get; set; }
    public int RotateSeconds { get; set; }
    public long RotateBytes { get; set; }

    // NEW: Service options
    public string StartupType { get; set; }   // "Manual", "Automatic", "Disabled"
    public int DelayedStartMs { get; set; }   // delay in milliseconds
    public bool AutoRestartOnCrash { get; set; }

    // UI-only fields
    private string _status;
    [JsonIgnore]
    public string Status
    {
        get => _status;
        set { _status = value; OnPropertyChanged(); }
    }

    private string _memoryUsage;
    [JsonIgnore]
    public string MemoryUsage
    {
        get => _memoryUsage;
        set { _memoryUsage = value; OnPropertyChanged(); }
    }

    private int _pid;
    [JsonIgnore]
    public int Pid
    {
        get => _pid;
        set { _pid = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public ICommand StartCommand { get; set; }

    [JsonIgnore]
    public ICommand StopCommand { get; set; }

    public event PropertyChangedEventHandler PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
