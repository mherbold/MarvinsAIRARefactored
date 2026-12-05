
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

using Simagic;

using Application = System.Windows.Application;

using MarvinsAIRARefactored.Classes;
using MarvinsAIRARefactored.Components;
using MarvinsAIRARefactored.Controls;
using MarvinsAIRARefactored.Pages;

namespace MarvinsAIRARefactored.Windows;

public partial class MainWindow : Window
{
	public enum AppPage
	{
		Help,
		RacingWheel,
		SteeringEffects,
		Pedals,
		ControllerProfiles,
		TyphoonWind,
		GTensioner,
		AdminBoxx,
		TrophyBoxx,
		Overlays,
		Sounds,
		SpeechToText,
		Commentary,
		TradingPaints,
		Accessibility,
		Graph, // retired (the graph is an overlay now) - kept so settings files that saved it as the default page still load
		Simulator,
		GameBridge,
		AppManager,
		AppSettings,
		Contribute,
		Donate
	};

	private const int UpdateInterval = 6;

	public static readonly HelpPage _helpPage = new();
	public static readonly RacingWheelPage _racingWheelPage = new();
	public static readonly SteeringEffectsPage _steeringEffectsPage = new();
	public static readonly PedalsPage _pedalsPage = new();
	public static readonly ControllerProfilesPage _controllerProfilesPage = new();
	public static readonly TyphoonWindPage _typhoonWindPage = new();
	public static readonly GTensionerPage _gTensionerPage = new();
	public static readonly OverlaysPage _overlaysPage = new();
	public static readonly SoundsPage _soundsPage = new();
	public static readonly SpeechToTextPage _speechToTextPage = new();
	public static readonly CommentaryPage _commentary = new();
	public static readonly TradingPaintsPage _tradingPaintsPage = new();
	public static readonly AccessibilityPage _accessibilityPage = new();
	public static readonly SimulatorPage _simulatorPage = new();
	public static readonly GameBridgePage _gameBridgePage = new();
	public static readonly AdminBoxxPage _adminBoxxPage = new();
	public static readonly TrophyBoxxPage _trophyBoxxPage = new();
	public static readonly AppManagerPage _appManagerPage = new();
	public static readonly AppSettingsPage _appSettingsPage = new();
	public static readonly ContributePage _contributePage = new();
	public static readonly DonatePage _donatePage = new();

	private string? _installerFilePath = null;
	private bool _initialized = false;
	private NotifyIcon? _notifyIcon = null;
	private bool _exitRequested = false;
	private int _updateCounter = UpdateInterval + 6;
	private DispatcherTimer? _displaySettingsChangedTimer = null;

	public MainWindow()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[MainWindow] Constructor >>>" );

		InitializeComponent();

		var version = Misc.GetVersion();

		app.Logger.WriteLine( $"[MainWindow] Version is {version}" );

		_appSettingsPage.UpdateLanguageOptions();

#if ADMINBOXX

		var iconUri = new Uri( "pack://application:,,,/MarvinsAIRARefactored;component/Artwork/AppIcon/adminboxx.ico" );

#else

		var iconUri = new Uri( "pack://application:,,,/MarvinsAIRARefactored;component/Artwork/AppIcon/maira-universal.ico" );

#endif

		Icon = BitmapFrame.Create( iconUri );

#if ADMINBOXX

		PreviewKeyDown += DeveloperPagesUnlock_PreviewKeyDown;

#endif

		app.Logger.WriteLine( "[MainWindow] <<< Constructor" );
	}

	public void Initialize()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[MainWindow] Initialize >>>" );

		_racingWheelPage.UpdateSteeringDeviceSection();

		AppMenuPopup.Initialize();

		var settings = MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings;

		if ( settings.AppRememberWindowPositionAndSize )
		{
			var rectangle = settings.AppWindowPositionAndSize;
			var dpiScale = settings.AppWindowDpiScale;

			// The saved rectangle is in WPF DIPs but the screen working areas are in physical pixels,
			// so convert using the DPI scale saved alongside the rectangle. Without this the check can
			// falsely pass on mixed-DPI multi-monitor setups and restore the window off-screen.
			var boundsInPixels = new Rectangle(
				(int) Math.Round( rectangle.X * dpiScale ),
				(int) Math.Round( rectangle.Y * dpiScale ),
				(int) Math.Round( rectangle.Width * dpiScale ),
				(int) Math.Round( rectangle.Height * dpiScale ) );

			if ( Misc.IsWindowTitleBarVisible( boundsInPixels, dpiScale ) )
			{
				Left = rectangle.Location.X;
				Top = rectangle.Location.Y;
				Width = rectangle.Size.Width;
				Height = rectangle.Size.Height;

				WindowStartupLocation = WindowStartupLocation.Manual;
			}
		}

		Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

		_initialized = true;

		RefreshWindow();

		app.Logger.WriteLine( "[MainWindow] <<< Initialize" );
	}

	public void RefreshWindow()
	{
		if ( !_initialized )
		{
			return;
		}

		Dispatcher.Invoke( () =>
		{
			var app = App.Instance!;

			// Mirror the whole window layout for right-to-left languages (Hebrew, Arabic, ...).
			// FlowDirection cascades to every child, so this single flip mirrors the entire UI.
			FlowDirection = MarvinsAIRARefactored.DataContext.DataContext.Instance.Localization.IsRightToLeft
				? System.Windows.FlowDirection.RightToLeft
				: System.Windows.FlowDirection.LeftToRight;

			// Re-localize the cached settings display strings (e.g. Strength's "100%"); these are only
			// rebuilt when a setting changes, so a runtime language switch needs an explicit refresh.
			MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings.UpdateLocalizedStrings();

#if ADMINBOXX

			Title = MarvinsAIRARefactored.DataContext.DataContext.Instance.Localization[ "AdminBoxx" ] + " " + Misc.GetVersion();

#else

			Title = MarvinsAIRARefactored.DataContext.DataContext.Instance.Localization[ "AppTitle" ] + " " + Misc.GetVersion();

			_racingWheelPage.UpdateSteeringDeviceOptions();
			_racingWheelPage.UpdateSteeringDeviceSection();
			_racingWheelPage.UpdateFFBGraphOptions();
			_racingWheelPage.UpdatePreviewRecordingsOptions();
			_racingWheelPage.UpdateLFERecordingDeviceOptions();

			_steeringEffectsPage.UpdateSeatOfPantsAlgorithmOptions();

			_pedalsPage.UpdateEffectOptions();

			_soundsPage.UpdateOutputDeviceOptions();

			_speechToTextPage.OnPageActivated();

			_commentary.OnPageActivated();

			_appSettingsPage.UpdateDefaultPageOptions();

			_gameBridgePage.Update();

			_accessibilityPage.Update();

#endif

			// these pages are also in the AdminBoxx build (G Tensioner once the developer pages are unlocked)

			_gTensionerPage.UpdateAxisModeOptions();
			_gTensionerPage.UpdateSeatOfPantsAlgorithmOptions();

			_appManagerPage.UpdateComboBoxOptions();

			AppMenuPopup.RelocalizeAppMenuItems();

			UpdateStatus();
			UpdatePedalsDevice();
			UpdateNotifyIcon();
		} );
	}

	public void UpdateStatus()
	{
		Dispatcher.Invoke( () =>
		{
			var app = App.Instance!;

			var localization = MarvinsAIRARefactored.DataContext.DataContext.Instance.Localization;

			var statusText1 = string.Empty;
			var statusText2 = string.Empty;
			var statusText3 = string.Empty;
			var statusText4 = string.Empty;

			var statusStyle = MairaStatusBar.StatusStyleEnum.Normal;

			if ( app.CloudService.CheckingForUpdate )
			{
				statusText1 = localization[ "CheckingForUpdate" ];

				statusStyle = MairaStatusBar.StatusStyleEnum.Warning;
			}
			else if ( app.CloudService.DownloadingUpdate )
			{
				statusText1 = localization[ "DownloadingUpdate" ];

				statusStyle = MairaStatusBar.StatusStyleEnum.Warning;
			}
			else if ( app.AdminBoxx.IsUpdating )
			{
				statusText1 = localization[ "AdminBoxxIsUpdating" ];
				statusText2 = $"{app.AdminBoxx.UpdateProgressPercent}{localization[ "Percent" ]}";

				statusStyle = MairaStatusBar.StatusStyleEnum.Warning;
			}
			else if ( app.TrophyBoxx.IsUpdating )
			{
				statusText1 = localization[ "TrophyBoxxIsUpdating" ];
				statusText2 = $"{app.TrophyBoxx.UpdateProgressPercent}{localization[ "Percent" ]}";

				statusStyle = MairaStatusBar.StatusStyleEnum.Warning;
			}
			else if ( app.Simulator.IsConnected )
			{
				statusText1 = app.Simulator.CarScreenName == string.Empty ? localization[ "Default" ] : app.Simulator.CarScreenName;
				statusText2 = app.Simulator.TrackDisplayName == string.Empty ? localization[ "Default" ] : app.Simulator.TrackDisplayName;
				statusText3 = app.Simulator.TrackConfigName == string.Empty ? localization[ "Default" ] : app.Simulator.TrackConfigName;
				statusText4 = localization[ app.Simulator.WeatherDeclaredWet ? "Wet" : "Dry" ];

				statusStyle = MairaStatusBar.StatusStyleEnum.Normal;
			}
			else
			{
				statusText1 = localization[ "SimulatorNotRunning" ];

				statusStyle = MairaStatusBar.StatusStyleEnum.Error;
			}

			StatusBar.StatusText1 = statusText1;
			StatusBar.StatusText2 = statusText2;
			StatusBar.StatusText3 = statusText3;
			StatusBar.StatusText4 = statusText4;

			StatusBar.StatusStyle = statusStyle;
		} );
	}


	public void UpdatePedalsDevice()
	{
		var app = App.Instance!;

		Dispatcher.Invoke( () =>
		{
			var localization = MarvinsAIRARefactored.DataContext.DataContext.Instance.Localization;

			_pedalsPage.Device_Label.Text = app.Pedals.PedalsDevice switch
			{
				HPR.PedalsDevice.P500 => localization[ "PedalsP500" ],
				HPR.PedalsDevice.P700 => localization[ "PedalsP700" ],
				HPR.PedalsDevice.P1000 => localization[ "PedalsP1000" ],
				HPR.PedalsDevice.P2000 => localization[ "PedalsP2000" ],
				_ => localization[ "PedalsNone" ],
			};
		} );
	}

	public void UpdateNotifyIcon()
	{
		var app = App.Instance!;

		Dispatcher.Invoke( () =>
		{
			var localization = MarvinsAIRARefactored.DataContext.DataContext.Instance.Localization;

			if ( _notifyIcon != null )
			{
				_notifyIcon.Visible = false;

				_notifyIcon.Dispose();
			}

			if ( MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings.AppMinimizeToSystemTray )
			{
#if !ADMINBOXX

				var resourceStream = Application.GetResourceStream( new Uri( "pack://application:,,,/MarvinsAIRARefactored;component/Artwork/AppIcon/maira-universal.ico" ) ).Stream;

#else

				var resourceStream = Application.GetResourceStream( new Uri( "pack://application:,,,/MarvinsAIRARefactored;component/Artwork/AppIcon/adminboxx.ico" ) ).Stream;

#endif

				_notifyIcon = new()
				{
					Icon = new Icon( resourceStream ),
					Visible = true,
					Text = localization[ "AppTitle" ],
					ContextMenuStrip = new ContextMenuStrip()
				};

#if ADMINBOXX

				_notifyIcon.Text = localization[ "AdminBoxx" ];

#endif

				_notifyIcon.ContextMenuStrip.Items.Add( localization[ "ShowWindow" ], null, ( s, e ) => MakeWindowVisible() );
				_notifyIcon.ContextMenuStrip.Items.Add( localization[ "ResetWindowPosition" ], null, ( s, e ) => ResetWindowPosition() );
				_notifyIcon.ContextMenuStrip.Items.Add( localization[ "ExitApp" ], null, ( s, e ) => ExitApp() );

				_notifyIcon.MouseClick += ( s, e ) =>
				{
					if ( e.Button == MouseButtons.Left )
					{
						MakeWindowVisible();
					}
					else if ( e.Button == MouseButtons.Right )
					{
						_notifyIcon.ContextMenuStrip?.Show( System.Windows.Forms.Cursor.Position );
					}
				};
			}
		} );
	}

	// Toggles MAIRA between the foreground and minimized, for the mappable "show / hide window" input.
	// First press brings the window to the foreground (even when it was merely hidden behind other
	// windows); a second press minimizes it again. Minimizing routes through Window_StateChanged, which
	// hides the window to the system tray when the "minimize to system tray" option is enabled, so this
	// works whether or not that option is on. Wrapped in Dispatcher.Invoke because input actions can
	// fire on the device-polling thread.
	public void ToggleWindowVisibility()
	{
		Dispatcher.Invoke( () =>
		{
			var app = App.Instance!;

			app.Logger.WriteLine( "[MainWindow] ToggleWindowVisibility >>>" );

			if ( IsVisible && ( WindowState != WindowState.Minimized ) && IsActive )
			{
				WindowState = WindowState.Minimized;
			}
			else
			{
				MakeWindowVisible();
			}

			app.Logger.WriteLine( "[MainWindow] <<< ToggleWindowVisibility" );
		} );
	}

	public void MakeWindowVisible()
	{
		// Restore to the normal state BEFORE the first Show(). When the app starts minimized to the
		// system tray the window has never been shown, so its first Show() would otherwise happen
		// while WindowState is still Minimized - WPF then creates its render surface at the minimized
		// (zero) size and the client area paints black until a later resize forces a recompose. Going
		// Normal first makes WPF compose at the real window size, so content renders immediately.
		// Only do this when the window is hidden or minimized — dialogs call this defensively before
		// showing themselves, and an already-visible maximized window must stay maximized.
		if ( !IsVisible || ( WindowState == WindowState.Minimized ) )
		{
			WindowState = WindowState.Normal;
		}

		Show();

		ForceWindowToForeground();

		Activate();

		Focus();

		// The display configuration may have changed while the window was hidden in the system tray,
		// leaving it stranded in dead space - recover it now that it is visible again.
		EnsureWindowIsOnAScreen();
	}

	// Windows fires DisplaySettingsChanged several times while a display configuration change settles
	// (once per monitor / DPI transition), so debounce with a short timer and run one check at the end.
	// SystemEvents handlers can fire on a broadcast thread, so hop to the dispatcher first.
	private void OnDisplaySettingsChanged( object? sender, EventArgs e )
	{
		Dispatcher.BeginInvoke( () =>
		{
			if ( _displaySettingsChangedTimer == null )
			{
				_displaySettingsChangedTimer = new DispatcherTimer
				{
					Interval = TimeSpan.FromSeconds( 1 )
				};

				_displaySettingsChangedTimer.Tick += ( s, args ) =>
				{
					_displaySettingsChangedTimer.Stop();

					EnsureWindowIsOnAScreen();
				};
			}

			_displaySettingsChangedTimer.Stop();
			_displaySettingsChangedTimer.Start();
		} );
	}

	// Recenters the main window on the primary screen if the user can no longer grab its title bar -
	// e.g. after a monitor layout change stranded it in a dead zone of the virtual desktop.
	public void EnsureWindowIsOnAScreen()
	{
		var app = App.Instance!;

		if ( !IsVisible || ( WindowState != WindowState.Normal ) || ( ActualWidth <= 0 ) || ( ActualHeight <= 0 ) )
		{
			return;
		}

		var dpiScale = VisualTreeHelper.GetDpi( this ).DpiScaleX;

		var boundsInPixels = new Rectangle(
			(int) Math.Round( Left * dpiScale ),
			(int) Math.Round( Top * dpiScale ),
			(int) Math.Round( ActualWidth * dpiScale ),
			(int) Math.Round( ActualHeight * dpiScale ) );

		if ( !Misc.IsWindowTitleBarVisible( boundsInPixels, dpiScale ) )
		{
			app.Logger.WriteLine( "[MainWindow] Main window is off-screen - recentering it on the primary screen" );

			CenterWindowOnPrimaryScreen();
		}
	}

	public void CenterWindowOnPrimaryScreen()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[MainWindow] CenterWindowOnPrimaryScreen >>>" );

		var primaryScreen = Screen.PrimaryScreen;

		if ( primaryScreen == null )
		{
			app.Logger.WriteLine( "[MainWindow] <<< CenterWindowOnPrimaryScreen (no primary screen)" );

			return;
		}

		WindowState = WindowState.Normal;

		var workingArea = primaryScreen.WorkingArea;

		var dpi = VisualTreeHelper.GetDpi( this );

		var windowWidthInPixels = ActualWidth * dpi.DpiScaleX;
		var windowHeightInPixels = ActualHeight * dpi.DpiScaleY;

		// Center in physical pixels, then convert back to DIPs with the window's *current* DPI scale -
		// WPF uses that same scale to convert Left/Top back to physical, so the window lands where we
		// computed even when it is currently on (or stranded near) a monitor with a different DPI.
		// Math.Max keeps the title bar on-screen when the window is larger than the working area.
		var leftInPixels = workingArea.X + Math.Max( 0.0, ( workingArea.Width - windowWidthInPixels ) / 2.0 );
		var topInPixels = workingArea.Y + Math.Max( 0.0, ( workingArea.Height - windowHeightInPixels ) / 2.0 );

		Left = leftInPixels / dpi.DpiScaleX;
		Top = topInPixels / dpi.DpiScaleY;

		app.Logger.WriteLine( "[MainWindow] <<< CenterWindowOnPrimaryScreen" );
	}

	// For the system tray context menu - an escape hatch that always brings the window back to the
	// primary screen, no matter where it ended up.
	public void ResetWindowPosition()
	{
		Dispatcher.Invoke( () =>
		{
			var app = App.Instance!;

			app.Logger.WriteLine( "[MainWindow] ResetWindowPosition >>>" );

			MakeWindowVisible();

			CenterWindowOnPrimaryScreen();

			app.Logger.WriteLine( "[MainWindow] <<< ResetWindowPosition" );
		} );
	}

	// Forces the main window to the foreground, working around Windows' foreground lock.
	//
	// When the app is launched with "start minimized to system tray", MainWindow.Show() is never
	// called at startup, so the process never owns the foreground. Windows then forbids it from
	// calling SetForegroundWindow, and a plain Show()/Activate()/Focus() only flashes the taskbar
	// button (the window won't appear until the user manually alt-tabs to it). Temporarily attaching
	// our input queue to the current foreground window's thread lifts that restriction long enough
	// to legitimately take the foreground.
	private void ForceWindowToForeground()
	{
		var hwnd = (HWND) new WindowInteropHelper( this ).EnsureHandle();

		var foregroundHwnd = PInvoke.GetForegroundWindow();

		if ( foregroundHwnd == hwnd )
		{
			return;
		}

		var currentThreadId = PInvoke.GetCurrentThreadId();
		var foregroundThreadId = PInvoke.GetWindowThreadProcessId( foregroundHwnd, out _ );

		var attachedToForegroundThread = false;

		if ( ( foregroundThreadId != 0 ) && ( foregroundThreadId != currentThreadId ) )
		{
			attachedToForegroundThread = PInvoke.AttachThreadInput( currentThreadId, foregroundThreadId, true );
		}

		_ = PInvoke.ShowWindow( hwnd, SHOW_WINDOW_CMD.SW_RESTORE );
		_ = PInvoke.SetForegroundWindow( hwnd );

		if ( attachedToForegroundThread )
		{
			PInvoke.AttachThreadInput( currentThreadId, foregroundThreadId, false );
		}
	}

	private void ExitApp()
	{
		_exitRequested = true;

		if ( _notifyIcon != null )
		{
			_notifyIcon.Visible = false;

			_notifyIcon.Dispose();
		}

		Close();
	}

	public void CloseAndLaunchInstaller( string installerFilePath )
	{
		_exitRequested = true;

		_installerFilePath = installerFilePath;

		Close();
	}

	private void Window_LocationChanged( object sender, EventArgs e )
	{
		AppMenuPopup.ReanchorIfOpen();

		if ( _initialized )
		{
			if ( IsVisible && ( WindowState == WindowState.Normal ) )
			{
				var settings = MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings;

				var rectangle = settings.AppWindowPositionAndSize;

				rectangle.Location = new System.Drawing.Point( (int) RestoreBounds.Left, (int) RestoreBounds.Top );

				settings.AppWindowPositionAndSize = rectangle;
				settings.AppWindowDpiScale = VisualTreeHelper.GetDpi( this ).DpiScaleX;
			}
		}
	}

	private void Window_SizeChanged( object sender, SizeChangedEventArgs e )
	{
		AppMenuPopup.ReanchorIfOpen();

		if ( _initialized )
		{
			if ( IsVisible && ( WindowState == WindowState.Normal ) )
			{
				var settings = MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings;

				var rectangle = settings.AppWindowPositionAndSize;

				rectangle.Size = new System.Drawing.Size( (int) RestoreBounds.Width, (int) RestoreBounds.Height );

				settings.AppWindowPositionAndSize = rectangle;
				settings.AppWindowDpiScale = VisualTreeHelper.GetDpi( this ).DpiScaleX;
			}
		}
	}

	private void Window_StateChanged( object sender, EventArgs e )
	{
		if ( MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings.AppMinimizeToSystemTray )
		{
			if ( WindowState == WindowState.Minimized )
			{
				Hide();
			}
		}
	}

	private void Window_Closing( object sender, CancelEventArgs e )
	{
		if ( !_exitRequested && MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings.AppMinimizeInsteadOfClosing )
		{
			e.Cancel = true;

			WindowState = WindowState.Minimized;

			return;
		}

		if ( _notifyIcon != null )
		{
			_notifyIcon.Visible = false;

			_notifyIcon.Dispose();
		}
	}

	private void Window_Closed( object sender, EventArgs e )
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[MainWindow] Window closed" );

		Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

		if ( _installerFilePath != null )
		{
			var processStartInfo = new ProcessStartInfo( _installerFilePath )
			{
				UseShellExecute = true
			};

			Process.Start( processStartInfo );
		}
	}

	private void PageName_TextBlock_PreviewMouseLeftButtonDown( object sender, MouseButtonEventArgs e )
	{
		AppMenuButton.IsMenuOpen = true;
	}

	// The status bar shows which car / track / configuration / weather the app is currently tuning for, so it is
	// also the way into the manager for the tuning profiles behind that.
	private void StatusBar_Click( object sender, RoutedEventArgs e )
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[MainWindow] StatusBar_Click >>>" );

		OpenTuningProfilesWindow();

		app.Logger.WriteLine( "[MainWindow] <<< StatusBar_Click" );
	}

	// Shared by the status bar and the tuning profiles app menu item - both show the same modal manager.
	public void OpenTuningProfilesWindow()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[MainWindow] OpenTuningProfilesWindow >>>" );

		var tuningProfilesWindow = new TuningProfilesWindow
		{
			Owner = this
		};

		tuningProfilesWindow.ShowDialog();

		app.Logger.WriteLine( "[MainWindow] <<< OpenTuningProfilesWindow" );
	}

#if ADMINBOXX

	#region Developer pages unlock (AdminBoxx build)

	// Typing this word (letters only, not case sensitive) while the AdminBoxx app is the foreground window
	// reveals the hidden device pages (TrophyBoxx, Typhoon Wind, G Tensioner). Typing it again hides them.
	public const string DeveloperPagesUnlockSequence = "boxxdev";

	private string _developerPagesTypedLetters = string.Empty;

	private void DeveloperPagesUnlock_PreviewKeyDown( object sender, System.Windows.Input.KeyEventArgs e )
	{
		var key = ( e.Key == Key.System ) ? e.SystemKey : e.Key;

		// shift / caps lock / etc. must not break up the sequence
		if ( key is Key.LeftShift or Key.RightShift or Key.CapsLock or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt )
		{
			return;
		}

		if ( ( key < Key.A ) || ( key > Key.Z ) )
		{
			_developerPagesTypedLetters = string.Empty;

			return;
		}

		var typedLetter = (char) ( 'a' + ( key - Key.A ) );

		_developerPagesTypedLetters += typedLetter;

		if ( _developerPagesTypedLetters.Length > DeveloperPagesUnlockSequence.Length )
		{
			_developerPagesTypedLetters = _developerPagesTypedLetters[ ^DeveloperPagesUnlockSequence.Length.. ];
		}

		if ( _developerPagesTypedLetters == DeveloperPagesUnlockSequence )
		{
			_developerPagesTypedLetters = string.Empty;

			ToggleDeveloperPages();
		}
	}

	private void ToggleDeveloperPages()
	{
		var app = App.Instance!;

		var settings = MarvinsAIRARefactored.DataContext.DataContext.Instance.Settings;

		var unlocked = !settings.AppDeveloperPagesUnlocked;

		app.Logger.WriteLine( $"[MainWindow] ToggleDeveloperPages >>> (unlocked: {unlocked})" );

		settings.AppDeveloperPagesUnlocked = unlocked;

		if ( !unlocked )
		{
			// hidden pages must not leave hardware running in the background with no way to switch it off

			if ( app.TrophyBoxx.IsConnected )
			{
				app.TrophyBoxx.Disconnect();
			}

			if ( app.TyphoonWind.IsConnected )
			{
				app.TyphoonWind.TestLeft( false );
				app.TyphoonWind.TestRight( false );
				app.TyphoonWind.Disconnect();
			}

			if ( app.GTensioner.IsConnected )
			{
				app.GTensioner.Disconnect();
			}

			_typhoonWindPage.ConnectToWind_MairaSwitch.IsOn = false;
			_gTensionerPage.ConnectToGt_MairaSwitch.IsOn = false;
		}

		AppMenuPopup.UpdateMenuItemVisibility();

		// landing on the first revealed page (or back on the AdminBoxx page) is the confirmation that it worked
		AppMenuButton.IsMenuOpen = false;
		AppMenuPopup.SelectedAppPage = unlocked ? AppPage.TrophyBoxx : AppPage.AdminBoxx;

		app.AudioManager.Play( "adminboxx_tone", settings.AdminBoxxVolume );

		app.Logger.WriteLine( "[MainWindow] <<< ToggleDeveloperPages" );
	}

	#endregion

#endif

	public void NavigateToOverlaySection( OverlaysPage.OverlaySection section )
	{
		AppMenuButton.IsMenuOpen = false;

		AppMenuPopup.SelectedAppPage = AppPage.Overlays;

		Dispatcher.BeginInvoke( DispatcherPriority.Loaded, () =>
		{
			_overlaysPage.ScrollToSection( AppPage_ScrollViewer, section );
		} );
	}

	private void OpenHelp_Executed( object sender, ExecutedRoutedEventArgs e )
	{
		HelpService.ExecuteOpenHelp( e.Parameter );
	}

	public void Tick( App app )
	{
		_updateCounter--;

		if ( _updateCounter <= 0 )
		{
			_updateCounter = UpdateInterval;

			_simulatorPage.HeaderData_HeaderDataViewer.InvalidateVisual();
			_simulatorPage.SessionInfo_SessionInfoViewer.InvalidateVisual();
			_simulatorPage.TelemetryData_TelemetryDataViewer.InvalidateVisual();

			_pedalsPage.UpdateEffectStatuses();
		}
	}
}
