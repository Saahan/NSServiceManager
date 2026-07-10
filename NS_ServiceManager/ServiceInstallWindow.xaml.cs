using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;

namespace NS_ServiceManager
{
    public partial class ServiceInstallWindow : Window
    {
        public ServiceInstallWindow()
        {
            InitializeComponent();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            // Validation
            if (string.IsNullOrWhiteSpace(ExePathBox.Text) || !File.Exists(ExePathBox.Text))
            {
                MessageBox.Show("Please select a valid executable path.", "Validation Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (string.IsNullOrWhiteSpace(ServiceNameBox.Text))
            {
                MessageBox.Show("Service Name is required.", "Validation Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (string.IsNullOrWhiteSpace(DisplayNameBox.Text))
            {
                MessageBox.Show("Display Name is required.", "Validation Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (string.IsNullOrWhiteSpace(StartupDirBox.Text) || !Directory.Exists(StartupDirBox.Text))
            {
                MessageBox.Show("Please select a valid startup directory.", "Validation Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var serviceInfo = new ServiceInfo
            {
                ExecutablePath = ExePathBox.Text,
                ServiceName = ServiceNameBox.Text,
                DisplayName = DisplayNameBox.Text,
                StartupDirectory = StartupDirBox.Text,
                Arguments = ArgumentsBox.Text,
                Description = DescriptionBox.Text
            };

            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");

            List<ServiceInfo> services = new List<ServiceInfo>();
            if (File.Exists(jsonPath))
            {
                string existingJson = File.ReadAllText(jsonPath);
                try
                {
                    services = JsonSerializer.Deserialize<List<ServiceInfo>>(existingJson) ?? new List<ServiceInfo>();
                }
                catch
                {
                    services = new List<ServiceInfo>();
                }
            }

            // Prevent duplicate service names
            var clash = services.FirstOrDefault(s => s.ServiceName.Equals(serviceInfo.ServiceName, StringComparison.OrdinalIgnoreCase));
            if (clash != null)
            {
                MessageBox.Show($"A service with the name '{serviceInfo.ServiceName}' already exists.", "Duplicate Service",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            services.Add(serviceInfo);
            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(services, options));

            // services command
            // sc create PitL2Api binPath= "\"C:\Users\saahanm\source\repos\NSServiceManager\NSWrapper\bin\Debug\net8.0\NSWrapper.exe\" --target \"C:\Users\saahanm\Downloads\Pit_L2_Api_Publish\Pit_L2_Api.exe\"" start= auto

            // 🔑 Register service with SCM using wrapper
            try
            {
                // Wrapper must be copied into WPF app’s output folder
                string wrapperPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NSWrapper.exe");

                if (!File.Exists(wrapperPath))
                {
                    MessageBox.Show($"Wrapper not found at {wrapperPath}. Copy NSWrapper.exe into your WPF app’s output folder.", "Error",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // Properly quoted binPath with arguments
                string binPath = $"\"{wrapperPath}\" --target \"{serviceInfo.ExecutablePath}\" --servicename \"{serviceInfo.ServiceName}\" --json \"{jsonPath}\" --args \"{serviceInfo.Arguments}\"";
                string createArgs = $"create {serviceInfo.ServiceName} binPath= \"{binPath}\" start= auto";

                Utilities.RunScCommand(createArgs);

                // Set display name separately
                string configArgs = $"config {serviceInfo.ServiceName} DisplayName= \"{serviceInfo.DisplayName}\"";
                Utilities.RunScCommand(configArgs);

                MessageBox.Show($"Service '{serviceInfo.ServiceName}' installed successfully.", "Success",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to install service: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }

            this.DialogResult = true;
            this.Close();
        }

        private void BrowseExeButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "Executable Files (*.exe)|*.exe",
                Title = "Select Service Executable"
            };

            if (dlg.ShowDialog() == true)
            {
                ExePathBox.Text = dlg.FileName;
                StartupDirBox.Text = Path.GetDirectoryName(dlg.FileName);
            }
        }

        private void BrowseDirButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                CheckFileExists = false,
                CheckPathExists = true,
                FileName = "Select this folder"
            };

            if (dlg.ShowDialog() == true)
            {
                StartupDirBox.Text = Path.GetDirectoryName(dlg.FileName);
            }
        }
    }
}
