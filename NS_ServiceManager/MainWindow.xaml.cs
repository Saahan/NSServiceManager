using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace NS_ServiceManager
{
    public partial class MainWindow : Window
    {
        public ObservableCollection<ServiceInfo> Services { get; set; } = new ObservableCollection<ServiceInfo>();
        private readonly DispatcherTimer _refreshTimer;

        public MainWindow()
        {
            InitializeComponent();
            this.Loaded += (s, e) => LoadServices();
            ServiceGrid.ItemsSource = Services;

            Utilities.LoadServicesIntoDropdown(ServiceDropdown);
            Utilities.LoadServicesIntoDropdown(OptionsServiceDropdown);
            _refreshTimer = new DispatcherTimer();
            _refreshTimer.Interval = TimeSpan.FromSeconds(5); // every 5 seconds
            _refreshTimer.Tick += (s, e) => RefreshServices();
            _refreshTimer.Start();

            // Ensure notes.txt exists
            string notesPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "notes.txt");
            if (!File.Exists(notesPath))
            {
                File.WriteAllText(notesPath, string.Empty); // create empty file
            }

            NotesTextBox.Text = File.ReadAllText(notesPath);
        }

        private void InstallServiceButton_Click(object sender, RoutedEventArgs e)
        {
            ServiceInstallWindow installWindow = new ServiceInstallWindow();
            if (installWindow.ShowDialog() == true)
            {
                // After saving, reload services.json
                LoadServices();
                Utilities.LoadServicesIntoDropdown(ServiceDropdown);
                Utilities.LoadServicesIntoDropdown(OptionsServiceDropdown);
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void LoadServices()
        {
            Services.Clear();
            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath)) return;

            var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath));
            if (services == null) return;

            foreach (var svc in services)
            {
                // Initialize UI-only fields in memory
                svc.Status = Utilities.GetServiceStatus(svc.ServiceName);
                svc.MemoryUsage = Utilities.GetMemoryUsage(svc.ServiceName);
                svc.Pid = svc.Status == "Running" ? Utilities.GetServicePid(svc.ServiceName) : 0;

                svc.StartCommand = new RelayCommand(() => Utilities.StartService(svc.ServiceName));
                svc.StopCommand = new RelayCommand(() => Utilities.StopService(svc.ServiceName));

                Services.Add(svc);
            }
        }

        public void RefreshServices()
        {
            foreach (var svc in Services)
            {
                svc.Status = Utilities.GetServiceStatus(svc.ServiceName);
                svc.MemoryUsage = Utilities.GetMemoryUsage(svc.ServiceName);
                // Update PID only if running
                svc.Pid = Utilities.GetServicePid(svc.ServiceName);
            }

            // ❌ Removed JSON write-back here
            // Status and memory are ephemeral, so keep them in memory only
        }

        private void RemoveServiceButton_Click(object sender, RoutedEventArgs e)
        {
            if (ServiceGrid.SelectedItem is not ServiceInfo selectedService)
            {
                MessageBox.Show("Please select a service to remove.", "No Selection",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                using var controller = new ServiceController(selectedService.ServiceName);

                // ✅ Failsafe: only allow removal if service is stopped
                if (controller.Status != ServiceControllerStatus.Stopped)
                {
                    MessageBox.Show($"Service '{selectedService.ServiceName}' must be stopped before it can be removed.",
                        "Service Running", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            catch
            {
                // If ServiceController throws, treat as not installed and allow removal from JSON
            }

            var confirm = MessageBox.Show($"Are you sure you want to remove '{selectedService.ServiceName}'?",
                "Confirm Removal", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
                return;

            try
            {
                // 1️⃣ Delete from SCM
                Utilities.RunScCommand($"delete {selectedService.ServiceName}");

                // 2️⃣ Remove from JSON
                string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
                if (File.Exists(jsonPath))
                {
                    var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();
                    services.RemoveAll(s => s.ServiceName.Equals(selectedService.ServiceName, StringComparison.OrdinalIgnoreCase));

                    var options = new JsonSerializerOptions { WriteIndented = true };
                    File.WriteAllText(jsonPath, JsonSerializer.Serialize(services, options));
                }

                // 3️⃣ Update UI
                Services.Remove(selectedService);

                MessageBox.Show($"Service '{selectedService.ServiceName}' removed successfully.", "Success",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to remove service: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }

            Utilities.LoadServicesIntoDropdown(ServiceDropdown);
            Utilities.LoadServicesIntoDropdown(OptionsServiceDropdown);
        }

        private void BrowseOutputFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "Select folder for output log files",
                FileName = "SelectFolder", // dummy file name
                Filter = "Folder|*.none"   // trick: forces folder selection
            };
            if (dlg.ShowDialog() == true)
            {
                // Get the folder path from the chosen "file"
                string folderPath = Path.GetDirectoryName(dlg.FileName);
                OutputFileTextBox.Text = folderPath;
            }
        }

        private void BrowseErrorFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "Select folder for error log files",
                FileName = "SelectFolder", // dummy file name
                Filter = "Folder|*.none"
            };
            if (dlg.ShowDialog() == true)
            {
                string folderPath = Path.GetDirectoryName(dlg.FileName);
                ErrorFileTextBox.Text = folderPath;
            }
        }

        private void ApplyLoggingSettings_Click(object sender, RoutedEventArgs e)
        {
            if (ServiceDropdown.SelectedItem is not ServiceInfo selectedService)
            {
                MessageBox.Show("Please select a service.", "No Selection",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath))
            {
                MessageBox.Show("services.json not found.", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 1️⃣ Read current JSON
            var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();

            // 2️⃣ Find the matching service
            var svc = services.Find(s => s.ServiceName.Equals(selectedService.ServiceName, StringComparison.OrdinalIgnoreCase));
            if (svc == null)
            {
                MessageBox.Show("Selected service not found in JSON.", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 3️⃣ Validate numeric fields
            if (!string.IsNullOrWhiteSpace(RotateSecondsTextBox.Text) &&
                !int.TryParse(RotateSecondsTextBox.Text, out int seconds))
            {
                MessageBox.Show("Rotate Every (seconds) must be a valid integer.", "Validation Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!string.IsNullOrWhiteSpace(RotateBytesTextBox.Text) &&
                !long.TryParse(RotateBytesTextBox.Text, out long bytes))
            {
                MessageBox.Show("Rotate By Size (bytes) must be a valid number.", "Validation Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 4️⃣ Update logging fields from UI (safe values)
            svc.OutputLogFile = OutputFileTextBox.Text;
            svc.ErrorLogFile = ErrorFileTextBox.Text;
            svc.RotateFiles = RotateFilesCheckBox.IsChecked == true;
            svc.RotateWhileRunning = RotateWhileRunningCheckBox.IsChecked == true;

            svc.RotateSeconds = string.IsNullOrWhiteSpace(RotateSecondsTextBox.Text) ? 0 : int.Parse(RotateSecondsTextBox.Text);
            svc.RotateBytes = string.IsNullOrWhiteSpace(RotateBytesTextBox.Text) ? 0 : long.Parse(RotateBytesTextBox.Text);

            // 5️⃣ Save updated list back to JSON
            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(services, options));

            MessageBox.Show($"Settings updated for {selectedService.ServiceName}", "Success",
                MessageBoxButton.OK, MessageBoxImage.Information);

            Utilities.LoadServicesIntoDropdown(ServiceDropdown);
            // 6️⃣ Refresh UI collection so dropdown/grid show latest values
            LoadServices();
        }

        private void ClearLoggingSettings_Click(object sender, RoutedEventArgs e)
        {
            if (ServiceDropdown.SelectedItem is not ServiceInfo selectedService)
            {
                MessageBox.Show("Please select a service.", "No Selection",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath))
            {
                MessageBox.Show("services.json not found.", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 1️⃣ Read current JSON
            var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();

            // 2️⃣ Find the matching service
            var svc = services.Find(s => s.ServiceName.Equals(selectedService.ServiceName, StringComparison.OrdinalIgnoreCase));
            if (svc == null)
            {
                MessageBox.Show("Selected service not found in JSON.", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 3️⃣ Reset logging fields
            svc.OutputLogFile = null;
            svc.ErrorLogFile = null;
            svc.RotateFiles = false;
            svc.RotateWhileRunning = false;
            svc.RotateSeconds = 0;
            svc.RotateBytes = 0;

            // 4️⃣ Save updated list back to JSON
            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(services, options));

            // 5️⃣ Clear UI fields
            OutputFileTextBox.Text = string.Empty;
            ErrorFileTextBox.Text = string.Empty;
            RotateFilesCheckBox.IsChecked = false;
            RotateWhileRunningCheckBox.IsChecked = false;
            RotateSecondsTextBox.Text = string.Empty;
            RotateBytesTextBox.Text = string.Empty;

            MessageBox.Show("Logging settings cleared.", "Info",
                MessageBoxButton.OK, MessageBoxImage.Information);

            // Refresh UI collection
            LoadServices();
        }

        private void ApplyOptions_Click(object sender, RoutedEventArgs e)
        {
            if (OptionsServiceDropdown.SelectedItem is not ServiceInfo selectedService)
            {
                MessageBox.Show("Please select a service.", "No Selection",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath))
            {
                MessageBox.Show("services.json not found.", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();
            var svc = services.Find(s => s.ServiceName.Equals(selectedService.ServiceName, StringComparison.OrdinalIgnoreCase));
            if (svc == null) return;

            // Validate delayed start (ignored for SCM, but still validated for JSON)
            if (!string.IsNullOrWhiteSpace(DelayedStartBox.Text) &&
                !int.TryParse(DelayedStartBox.Text, out int delayMs))
            {
                MessageBox.Show("Delayed Start must be a valid integer (ms).", "Validation Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Save values to JSON
            svc.StartupType = (StartupTypeDropdown.SelectedItem as ComboBoxItem)?.Content.ToString();
            svc.DelayedStartMs = string.IsNullOrWhiteSpace(DelayedStartBox.Text) ? 0 : int.Parse(DelayedStartBox.Text);
            svc.AutoRestartOnCrash = AutoRestartCheckBox.IsChecked == true;

            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(services, options));

            // --- Apply to SCM ---
            try
            {
                // Startup type
                if (!string.IsNullOrEmpty(svc.StartupType))
                {
                    string scStartType = svc.StartupType.ToLower() switch
                    {
                        "automatic" => "auto",
                        "manual" => "demand",
                        "disabled" => "disabled",
                        _ => "demand"
                    };

                    Utilities.RunScCommand($"config {svc.ServiceName} start= {scStartType}");
                }

                // Restart on crash
                if (svc.AutoRestartOnCrash)
                {
                    // Restart after 60 seconds, reset counter after 0 seconds
                    Utilities.RunScCommand($"failure {svc.ServiceName} actions= restart/60000 reset= 0");
                }
                else
                {
                    // Clear failure actions
                    Utilities.RunScCommand($"failure {svc.ServiceName} actions= \"\" reset= 0");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to apply options to SCM: {ex.Message}", "SCM Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }

            MessageBox.Show($"Options updated for {svc.ServiceName}", "Success",
                MessageBoxButton.OK, MessageBoxImage.Information);

            Utilities.LoadServicesIntoDropdown(OptionsServiceDropdown);
        }

        private void ResetOptions_Click(object sender, RoutedEventArgs e)
        {
            if (OptionsServiceDropdown.SelectedItem is not ServiceInfo selectedService)
                return;

            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath)) return;

            var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();
            var svc = services.Find(s => s.ServiceName.Equals(selectedService.ServiceName, StringComparison.OrdinalIgnoreCase));
            if (svc == null) return;

            svc.StartupType = "Manual";
            svc.DelayedStartMs = 0;
            svc.AutoRestartOnCrash = false;

            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(services, options));

            StartupTypeDropdown.SelectedIndex = 0;
            DelayedStartBox.Text = string.Empty;
            AutoRestartCheckBox.IsChecked = false;

            MessageBox.Show("Options reset.", "Info",
                MessageBoxButton.OK, MessageBoxImage.Information);

            Utilities.LoadServicesIntoDropdown(OptionsServiceDropdown);
        }

        private void ServiceDropdown_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ServiceDropdown.SelectedItem is not ServiceInfo selectedService)
                return;

            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath)) return;

            var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();
            var svc = services.Find(s => s.ServiceName.Equals(selectedService.ServiceName, StringComparison.OrdinalIgnoreCase));
            if (svc == null) return;

            // Populate UI fields from JSON
            OutputFileTextBox.Text = svc.OutputLogFile ?? string.Empty;
            ErrorFileTextBox.Text = svc.ErrorLogFile ?? string.Empty;
            RotateFilesCheckBox.IsChecked = svc.RotateFiles;
            RotateWhileRunningCheckBox.IsChecked = svc.RotateWhileRunning;
            RotateSecondsTextBox.Text = svc.RotateSeconds > 0 ? svc.RotateSeconds.ToString() : string.Empty;
            RotateBytesTextBox.Text = svc.RotateBytes > 0 ? svc.RotateBytes.ToString() : string.Empty;
        }

        private void OptionsServiceDropdown_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (OptionsServiceDropdown.SelectedItem is not ServiceInfo selectedService)
                return;

            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath)) return;

            var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();
            var svc = services.Find(s => s.ServiceName.Equals(selectedService.ServiceName, StringComparison.OrdinalIgnoreCase));
            if (svc == null) return;

            // Populate UI fields from JSON
            if (!string.IsNullOrEmpty(svc.StartupType))
            {
                foreach (ComboBoxItem item in StartupTypeDropdown.Items)
                {
                    if (item.Content.ToString().Equals(svc.StartupType, StringComparison.OrdinalIgnoreCase))
                    {
                        StartupTypeDropdown.SelectedItem = item;
                        break;
                    }
                }
            }

            else
            {
                StartupTypeDropdown.SelectedIndex = 0; // default to Manual
            }

            DelayedStartBox.Text = svc.DelayedStartMs > 0 ? svc.DelayedStartMs.ToString() : string.Empty;
            AutoRestartCheckBox.IsChecked = svc.AutoRestartOnCrash;
        }

        private void SaveNotesButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string notesPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "notes.txt");
                File.WriteAllText(notesPath, NotesTextBox.Text);

                MessageBox.Show("Notes saved successfully.", "Success",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to save notes: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

    }
}