using System;
using Microsoft.Gaming.XboxGameBar;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace PcMonitor.Widget
{
    public sealed partial class App : Application
    {
        private XboxGameBarWidget _widget;

        public App()
        {
            InitializeComponent();
            Suspending += (_, __) => _widget = null;
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            var widgetArgs = args as XboxGameBarWidgetActivatedEventArgs;
            if (widgetArgs == null || !widgetArgs.IsLaunchActivation) return;

            var frame = new Frame();
            Window.Current.Content = frame;
            _widget = new XboxGameBarWidget(widgetArgs, Window.Current.CoreWindow, frame);
            frame.Navigate(typeof(WidgetPage), _widget);
            Window.Current.Closed += OnClosed;
            Window.Current.Activate();
        }

        // Launched from the Start menu: explain where to find the widget.
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            var frame = new Frame();
            Window.Current.Content = frame;
            frame.Navigate(typeof(WidgetPage));
            Window.Current.Activate();
        }

        private void OnClosed(object sender, Windows.UI.Core.CoreWindowEventArgs e)
        {
            _widget = null;
            Window.Current.Closed -= OnClosed;
        }
    }
}
