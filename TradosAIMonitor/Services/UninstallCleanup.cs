using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using TradosAIMonitor.Resources;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// What the application does when the uninstaller starts it, before the program's files are deleted.
    /// It is done here and not in the installer, because the application has every language.
    /// </summary>
    public static class UninstallCleanup
    {
        // TradosAIMonitor.iss uses the same switches
        public const string Switch = "--uninstall";
        public const string SilentSwitch = "--silent";

        private static string DataFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TradosAIMonitor");

        /// <summary>
        /// Removes the certificate, and the data when the user says so. A silent run asks nothing and keeps the data.
        /// </summary>
        public static void Run(bool isSilent)
        {
            LogManager.Info($"Cleaning up before the application is uninstalled, silent: {isSilent}");
            var deleteData = false;

            if (isSilent)
            {
                // Windows would ask before it deletes a trusted certificate. Without its key nobody can use it
                TrustedCertificates.RemoveKeys();
            }
            else
            {
                var owner = ShowOwner();

                if (File.Exists(Path.Combine(DataFolder, "tradosai.db")))
                {
                    deleteData = LocalMessageBox.Show(
                        Strings.Uninstall_DeleteDataQuestion,
                        Strings.App_Title,
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question,
                        MessageBoxResult.No) == MessageBoxResult.Yes;
                }

                if (TrustedCertificates.HasAny())
                {
                    LocalMessageBox.Show(
                        Strings.Uninstall_CertificateMessage,
                        Strings.App_Title,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                TrustedCertificates.RemoveAll();
                owner.Close();
            }

            MonitorCertificate.Delete();
            LogManager.Info($"Clean-up finished, delete the data: {deleteData}");

            // Nothing is logged after this, because it would write a new log
            LogManager.Shutdown();

            if (deleteData && !DeleteData(DataFolder))
            {
                LocalMessageBox.Show(
                    string.Format(Strings.Uninstall_DeleteError, DataFolder),
                    Strings.App_Title,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// Deletes the files that the application and its earlier versions wrote. Anything else in the folder stays.
        /// Returns false when one of them could not be deleted.
        /// </summary>
        public static bool DeleteData(string folder)
        {
            if (!Directory.Exists(folder))
                return true;

            var logs = Path.Combine(folder, "logs");
            var archive = Path.Combine(logs, "archive");
            var files = Find(folder, "tradosai.db*", "language.txt", "license.key", "certificate.dat*")
                .Concat(Find(logs, "TradosAIMonitor-*.log"))
                .Concat(Find(archive, "TradosAIMonitor-*.log"));

            var isComplete = true;
            foreach (var file in files.ToList())
                isComplete &= TryDelete(() => File.Delete(file));

            foreach (var directory in new[] { archive, logs, folder })
            {
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    isComplete &= TryDelete(() => Directory.Delete(directory));
            }

            return isComplete;
        }

        private static IEnumerable<string> Find(string folder, params string[] patterns)
        {
            return Directory.Exists(folder)
                ? patterns.SelectMany(pattern => Directory.GetFiles(folder, pattern))
                : Enumerable.Empty<string>();
        }

        private static bool TryDelete(Action delete)
        {
            try
            {
                delete();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // The questions would otherwise open behind the uninstaller, or on another screen.
        // The user has just clicked in the uninstaller, so the pointer is on the right one
        private static Window ShowOwner()
        {
            var owner = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Opacity = 0,
                Width = 1,
                Height = 1,
                ShowInTaskbar = false,
                Topmost = true
            };
            owner.Show();

            if (GetCursorPos(out var pointer))
                SetWindowPos(new WindowInteropHelper(owner).Handle, IntPtr.Zero, pointer.X, pointer.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER);

            owner.Activate();
            return owner;
        }

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;

        [StructLayout(LayoutKind.Sequential)]
        private struct ScreenPoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out ScreenPoint point);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
