using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace TradosAIMonitor
{
    public static class AccessibilityHelper
    {
        /// <summary>
        /// Announces a message to screen readers using automation events
        /// </summary>
        public static void Announce(string message, FrameworkElement element)
        {
            if (element == null || string.IsNullOrEmpty(message))
                return;

            try
            {
                if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                {
                    var peer = UIElementAutomationPeer.FromElement(element);
                    if (peer != null)
                    {
                        peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Accessibility announcement failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Announces a notification message to screen readers
        /// </summary>
        public static void AnnounceNotification(string message, FrameworkElement? element = null)
        {
            if (string.IsNullOrEmpty(message))
                return;

            try
            {
                // For WPF, we can use automation properties on a live region
                if (element != null)
                {
                    AutomationProperties.SetLiveSetting(element, AutomationLiveSetting.Polite);
                    element.SetValue(AutomationProperties.NameProperty, message);

                    if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                    {
                        var peer = UIElementAutomationPeer.FromElement(element);
                        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Accessibility notification failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Sets up an element as a live region for screen readers
        /// </summary>
        public static void SetupLiveRegion(FrameworkElement element, AutomationLiveSetting setting = AutomationLiveSetting.Polite)
        {
            if (element == null)
                return;

            try
            {
                AutomationProperties.SetLiveSetting(element, setting);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to setup live region: {ex.Message}");
            }
        }
    }
}