using BeoControlBlazorServices;

namespace BeoControlMaui
{
    public partial class App : Application
    {
        private readonly DeviceService _deviceService;

        public App(DeviceService deviceService)
        {
            _deviceService = deviceService;
            InitializeComponent();
        }

        protected override void OnStart()
        {
            base.OnStart();
            if (!OperatingSystem.IsWindows())
                _ = _deviceService.AutoConnectAsync();
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            var window = new Window(new MainPage()) { Title = "BC" };
#if MACCATALYST
            // the setup does not come through here, so a further window is a second remote (restored or Cmd+N)
            if (Windows.Count > 0)
                window.Created += (_, _) => Dispatcher.Dispatch(() => CloseWindow(window));
            else
                SizeToRemote(window);
#endif
            return window;
        }

#if MACCATALYST
        private const double RemoteWidth = 210;   // keep in sync with --body-width in wwwroot/app.css
        private const double MinRemoteHeight = 400;

        /// <summary>
        /// Window as wide as the remote, at the right screen edge; only the height can be changed and is
        /// remembered. Mac Catalyst ignores Width/Height: the limits set the width, the scene the height.
        /// </summary>
        private void SizeToRemote(Window window)
        {
            var geometry = _deviceService.Settings.LastWinPosition;
            window.MinimumWidth = window.MaximumWidth = RemoteWidth;
            window.MinimumHeight = MinRemoteHeight;

            var saveTimer = Dispatcher.CreateTimer();
            saveTimer.Interval = TimeSpan.FromMilliseconds(500);   // save once when resizing pauses, not per pixel
            saveTimer.IsRepeating = false;
            saveTimer.Tick += (_, _) =>
            {
                if (WindowPlacement.Scene(window) is not { } scene)
                    return;
                var frame = WindowPlacement.Frame(scene);
                if ((int)frame.Height == geometry.WindowHeight)
                    return;
                geometry.WindowWidth = (int)frame.Width;
                geometry.WindowHeight = (int)frame.Height;
                _deviceService.Settings.Save();
            };

            // the width limit has to be applied first, the position depends on it
            window.Created += (_, _) => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () =>
            {
                BorderlessWindow.Apply(window);
                if (WindowPlacement.Scene(window) is { } scene)
                    WindowPlacement.PlaceRemote(scene, geometry.WindowHeight);
                window.SizeChanged += (_, _) =>
                {
                    saveTimer.Stop();
                    saveTimer.Start();
                };
            });
        }
#endif
    }
}
