using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class LogTextTests
    {
        [Theory]
        [InlineData(@"Snapshot saved: C:\Users\Jo Smith\AppData\Local\Temp\a.json", @"Snapshot saved: %USERPROFILE%\AppData\Local\Temp\a.json")]
        [InlineData(@"Could not find 'c:\users\jo smith'", "Could not find '%USERPROFILE%'")]
        [InlineData(@"C:\Users\JOSMIT~1\AppData\a.json and C:\Users\Other\b.txt", @"C:\Users\...\AppData\a.json and C:\Users\...\b.txt")]
        [InlineData("file:///C:/Users/JOSMIT~1/a.json", "file:///C:/Users/.../a.json")]
        [InlineData(@"C:\Program Files\TradosAIMonitor\Watchdog.exe", @"C:\Program Files\TradosAIMonitor\Watchdog.exe")]
        [InlineData("Model: gpt-5.4-mini", "Model: gpt-5.4-mini")]
        public void A_path_does_not_have_the_users_name(string text, string expected)
        {
            Assert.Equal(expected, LogText.WithoutUserName(text, @"C:\Users\Jo Smith"));
        }

        [Fact]
        public void A_user_folder_in_another_place_is_replaced_too()
        {
            Assert.Equal(@"%USERPROFILE%\a.txt", LogText.WithoutUserName(@"D:\Profiles\jo\a.txt", @"D:\Profiles\jo"));
            Assert.Equal("text", LogText.WithoutUserName("text", ""));
        }

        [Fact]
        public void The_proxy_settings_are_named_without_their_addresses()
        {
            var state = new ProxySnapshot.ProxyState { ProxyEnable = 1, ProxyServer = "proxy.company.example:8080", ProxyOverride = "*.company.example", AutoConfigURL = "" };

            Assert.Equal("Enable=1, Server=set, Exceptions=set, PAC=not set", LogText.Of(state));
        }

        [Fact]
        public void Logs_older_than_seven_days_are_deleted()
        {
            var folder = Path.Combine(Path.GetTempPath(), $"TradosAIMonitorTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(folder);
            try
            {
                for (int days = 1; days <= 10; days++)
                {
                    var time = DateTime.Today.AddDays(-days).AddHours(12);
                    var path = Path.Combine(folder, $"TradosAIMonitor-{time:yyyy-MM-dd}.log");
                    File.WriteAllText(path, "old");
                    File.SetCreationTime(path, time);
                    File.SetLastWriteTime(path, time);
                }

                // The application's own settings, with another folder and without the console
                var config = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "NLog.config"));
                config.Descendants().Single(element => element.Name.LocalName == "variable").SetAttributeValue("value", folder);
                config.Descendants().Where(element => (string?)element.Attribute("writeTo") == "console").Remove();
                var configPath = Path.Combine(folder, "NLog.config");
                config.Save(configPath);
                using (var factory = new NLog.LogFactory())
                {
                    factory.Configuration = new NLog.Config.XmlLoggingConfiguration(configPath, factory);
                    factory.GetLogger("test").Info("new");
                    factory.Flush();
                }

                var dates = Directory.GetFiles(folder, "*.log").Select(path => DateTime.Parse(Regex.Match(path, @"\d{4}-\d\d-\d\d(?=\.log$)").Value)).ToList();
                Assert.Contains(DateTime.Today, dates);
                Assert.Contains(DateTime.Today.AddDays(-6), dates);
                Assert.DoesNotContain(dates, date => date < DateTime.Today.AddDays(-7));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
