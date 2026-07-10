using NS_ServiceManager;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace NS_ServiceManager
{
    public class Utilities
    {
        public static void RunScCommand(string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            proc.WaitForExit();
            string output = proc.StandardOutput.ReadToEnd();
            string error = proc.StandardError.ReadToEnd();
            if (!string.IsNullOrWhiteSpace(error))
            {
                throw new InvalidOperationException(error);
            }
        }

        public static string GetServiceStatus(string serviceName)
        {
            try
            {
                using var controller = new ServiceController(serviceName);
                return controller.Status.ToString();
            }
            catch
            {
                return "Not Installed";
            }
        }

        public static string GetMemoryUsage(string serviceName)
        {
            try
            {
                using var controller = new ServiceController(serviceName);
                if (controller.Status != ServiceControllerStatus.Running)
                    return "Stopped";

                // Get the process ID from WMI
                var searcher = new System.Management.ManagementObjectSearcher(
                    $"SELECT ProcessId FROM Win32_Service WHERE Name = '{serviceName}'");

                foreach (var obj in searcher.Get())
                {
                    int pid = Convert.ToInt32(obj["ProcessId"]);
                    if (pid > 0)
                    {
                        var proc = Process.GetProcessById(pid);
                        long mem = proc.WorkingSet64; // bytes
                        return $"{mem / 1024 / 1024} MB";
                    }
                }

                return "N/A";
            }
            catch
            {
                return "N/A";
            }
        }

        public static void StartService(string serviceName)
        {
            try
            {
                // 1️⃣ Read JSON
                string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
                var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath)) ?? new List<ServiceInfo>();
                var svc = services.Find(s => s.ServiceName.Equals(serviceName, StringComparison.OrdinalIgnoreCase));

                if (svc == null)
                {
                    MessageBox.Show($"Service {serviceName} not found in JSON.");
                    return;
                }

                // 2️⃣ Start the Windows service via SCM (which will run the wrapper)
                using var controller = new ServiceController(serviceName);
                if (controller.Status != ServiceControllerStatus.Running)
                {
                    controller.Start();
                    controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error starting {serviceName}: {ex.Message}");
            }
        }

        public static void StopService(string serviceName)
        {
            try
            {
                using var controller = new ServiceController(serviceName);
                if (controller.Status != ServiceControllerStatus.Stopped)
                {
                    controller.Stop();
                    controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error stopping {serviceName}: {ex.Message}");
            }
        }

        public static int GetServicePid(string serviceName)
        {
            try
            {
                using var controller = new ServiceController(serviceName);
                if (controller.Status != ServiceControllerStatus.Running)
                    return 0;

                var searcher = new ManagementObjectSearcher(
                    $"SELECT ProcessId FROM Win32_Service WHERE Name = '{serviceName}'");

                foreach (var obj in searcher.Get())
                {
                    return Convert.ToInt32(obj["ProcessId"]);
                }
                return 0;
            }
            catch
            {
                return 0;
            }
        }

        public static void LoadServicesIntoDropdown(ComboBox comboBox)
        {
            string jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (!File.Exists(jsonPath)) return;

            try
            {
                var services = JsonSerializer.Deserialize<List<ServiceInfo>>(File.ReadAllText(jsonPath));
                if (services != null)
                {
                    comboBox.ItemsSource = services;
                    comboBox.DisplayMemberPath = "ServiceName";   // what shows in the dropdown
                    comboBox.SelectedValuePath = "ExecutablePath"; // optional: underlying value
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error loading services.json: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
