
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

using IRSDKSharper;

using MarvinsAIRARefactored.Classes;
using MarvinsAIRARefactored.Windows;

using Color = MarvinsAIRARefactored.Classes.Color;
using Timer = System.Timers.Timer;

namespace MarvinsAIRARefactored.Components;

// The TrophyBoxx is the same hardware as the AdminBoxx (an 8 x 4 NeoTrellis LED grid on the same USB board) but
// with LEDs only - no buttons. It mirrors the iRacing session flags as colors on the grid: the AdminBoxx's waving
// flag animations whenever a flag comes out, and the current track condition as a steady color in between. There
// is no button handling and no audio. It has its own firmware (TrophyBoxx\code.py), which answers the version
// request with "T<version>" where the AdminBoxx firmware answers "V<version>" - that is how the two devices are
// told apart, so each connection only ever claims (and updates the firmware of) its own kind of device.
//
// Offered in the AdminBoxx build only, behind the developer pages unlock (see MainWindow.DeveloperPagesUnlockSequence).
public partial class TrophyBoxx
{
	public bool IsConnected { get; private set; } = false;
	public bool IsUpdating { get; private set; } = false;
	public int UpdateProgressPercent { get; private set; } = 0;

	private const int _numColumns = 8;
	private const int _numRows = 4;

	// Same USB board (VID/PID) as the AdminBoxx - the probe only accepts a "T<version>" answer to the version request,
	// so an AdminBoxx on another port is skipped. "MI_00" is an ordering hint so the data port is probed first.
	private readonly UsbSerialPortHelper _usbSerialPortHelper = new( string.Empty, "MI_00", "239A", "80F2", probeData: [ 130, 255 ], probeResponseRegex: StaticVersionNumberRegex );

	private readonly Color[,] _colors = new Color[ _numRows, _numColumns ];

	private bool _shownYellowFlag = false;
	private bool _shownOneLapToGreenFlag = false;
	private bool _shownStartReadyFlag = false;
	private bool _shownStartSetFlag = false;
	private bool _shownGreenFlag = false;
	private bool _shownWhiteFlag = false;
	private bool _shownCheckeredFlag = false;
	private bool _shownBlackFlag = false;
	private bool _shownBlueFlag = false;
	private bool _shownRedFlag = false;

	private int _wavingFlagCounter = 0;
	private int _wavingFlagNumberOfTimes = 0;
	private int _wavingFlagState = 0;
	private Color _wavingFlagColor = AdminBoxx.Disabled;
	private bool _wavingFlagCheckered = false;

	private int _testCounter = 0;
	private int _testState = 0;

	private float _brightness = 1f;

	private int _pingCounter = 0;

	private int _updatePyCurrentLine = 0;
	private string[]? _updatePyLines = null;

	private bool _deviceScanAttempted = false;

	private readonly ConcurrentQueue<(int y, int x)> _ledUpdateConcurrentQueue = new();
	private readonly HashSet<(int y, int x)> _ledUpdateHashSet = [];
	private readonly Lock _lock = new();

	private readonly Timer _timer = new( 10 );

	[GeneratedRegex( @"^T([\d.]+)$", RegexOptions.Compiled )]
	private static partial Regex VersionNumberRegex();
	private static readonly Regex StaticVersionNumberRegex = VersionNumberRegex();

	[GeneratedRegex( @"^N$", RegexOptions.Compiled )]
	private static partial Regex NextLineRegex();
	private static readonly Regex StaticNextLineRegex = NextLineRegex();

	[GeneratedRegex( @"^VERSION = ""(?<version>[\d.]+)""", RegexOptions.Compiled | RegexOptions.Multiline )]
	private static partial Regex CodePyVersionRegex();
	private static readonly Regex StaticCodePyVersionRegex = CodePyVersionRegex();

	public TrophyBoxx()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] Constructor >>>" );

		_usbSerialPortHelper.DataReceived += OnDataReceived;
		_usbSerialPortHelper.PortClosed += OnPortClosed;

		_timer.Elapsed += OnTimer;

		app.Logger.WriteLine( "[TrophyBoxx] <<< Constructor" );
	}

	public void Shutdown()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] Shutdown >>>" );

		_timer.Stop();

		if ( IsConnected )
		{
			IsConnected = false;

			_usbSerialPortHelper.Close();
		}

		app.Logger.WriteLine( "[TrophyBoxx] <<< Shutdown" );
	}

	// The serial port device scan is slow (WMI enumeration plus handshake probes), so it does not run at
	// startup - it runs lazily on the first Connect() and on demand from the retry button on the page.
	public void ScanForDevice()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] ScanForDevice >>>" );

		_deviceScanAttempted = true;

		_usbSerialPortHelper.Initialize();

		app.Dispatcher.Invoke( () =>
		{
			if ( _usbSerialPortHelper.DeviceFound )
			{
				MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.IsEnabled = true;
				MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.ErrorMessage = string.Empty;
				MainWindow._trophyBoxxPage.RetryDevice_MairaButton.Visibility = System.Windows.Visibility.Collapsed;
			}
			else
			{
				MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.IsEnabled = false;
				MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.ErrorMessage = _usbSerialPortHelper.LastErrorMessage;
				MainWindow._trophyBoxxPage.RetryDevice_MairaButton.Visibility = System.Windows.Visibility.Visible;
			}
		} );

		app.Logger.WriteLine( "[TrophyBoxx] <<< ScanForDevice" );
	}

	public void RetryDevice()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] RetryDevice >>>" );

		ScanForDevice();

		app.Logger.WriteLine( "[TrophyBoxx] <<< RetryDevice" );
	}

	public bool Connect()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] Connect >>>" );

		var scanRanThisConnect = false;

		if ( !_deviceScanAttempted )
		{
			ScanForDevice();

			scanRanThisConnect = true;
		}

		IsConnected = _usbSerialPortHelper.Open();

		if ( !IsConnected && !scanRanThisConnect )
		{
			// The device may have re-enumerated on a different COM port (hard reset after a firmware update, or a replug)
			app.Logger.WriteLine( "[TrophyBoxx] Open failed - rescanning for the device and retrying" );

			_usbSerialPortHelper.Initialize();

			IsConnected = _usbSerialPortHelper.Open();
		}

		if ( IsConnected )
		{
			app.Dispatcher.Invoke( () => MainWindow._trophyBoxxPage.Test.Disabled = false );

			_pingCounter = 100;

			_timer.Start();

			UpdateColors( AdminBoxx._blueNoiseLedOrder, true );

			RequestVersionNumber();
		}

		app.Dispatcher.Invoke( () =>
		{
			MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.IsOn = IsConnected;
			MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.ErrorMessage = IsConnected ? string.Empty : _usbSerialPortHelper.LastErrorMessage;
		} );

		app.Logger.WriteLine( "[TrophyBoxx] <<< Connect" );

		return IsConnected;
	}

	public void Disconnect()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] Disconnect >>>" );

		IsConnected = false;

		_timer.Stop();

		_usbSerialPortHelper.Close();

		_testCounter = 0;
		_wavingFlagCounter = 0;

		app.Dispatcher.Invoke( () =>
		{
			MainWindow._trophyBoxxPage.Test.Disabled = true;
			MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.IsOn = false;
			MainWindow._trophyBoxxPage.ConnectToTrophyBoxx_MairaSwitch.ErrorMessage = string.Empty;
		} );

		app.Logger.WriteLine( "[TrophyBoxx] <<< Disconnect" );
	}

	public void ResendAllLEDs()
	{
		using ( _lock.EnterScope() )
		{
			foreach ( var (x, y) in AdminBoxx._blueNoiseLedOrder )
			{
				var coord = (y, x);

				if ( _ledUpdateHashSet.Add( coord ) )
				{
					_ledUpdateConcurrentQueue.Enqueue( coord );
				}
			}
		}
	}

	public void SimulatorConnected()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] SimulatorConnected >>>" );

		UpdateColors( AdminBoxx._blueNoiseLedOrder, true );

		app.Logger.WriteLine( "[TrophyBoxx] <<< SimulatorConnected" );
	}

	public void SimulatorDisconnected()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] SimulatorDisconnected >>>" );

		UpdateColors( AdminBoxx._blueNoiseLedOrder, true );

		app.Logger.WriteLine( "[TrophyBoxx] <<< SimulatorDisconnected" );
	}

	public void StartTestCycle()
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] StartTestCycle >>>" );

		_testState = 0;
		_testCounter = 1;

		app.Logger.WriteLine( "[TrophyBoxx] <<< StartTestCycle" );
	}

	// Waves a flag whenever one comes out - the same flags, colors and wave counts as the AdminBoxx
	public void SessionFlagsChanged()
	{
		var app = App.Instance!;

		if ( !IsConnected )
		{
			return;
		}

		var sessionFlags = app.Simulator.SessionFlags;

		// yellow flag / caution flag

		if ( ( sessionFlags & ( IRacingSdkEnum.Flags.YellowWaving | IRacingSdkEnum.Flags.CautionWaving ) ) != 0 )
		{
			if ( !_shownYellowFlag )
			{
				_shownYellowFlag = true;

				WaveFlag( AdminBoxx.Yellow, 3 );
			}
		}
		else
		{
			_shownYellowFlag = false;
		}

		// one lap to green

		if ( ( sessionFlags & IRacingSdkEnum.Flags.OneLapToGreen ) != 0 )
		{
			if ( !_shownOneLapToGreenFlag )
			{
				_shownOneLapToGreenFlag = true;

				WaveFlag( AdminBoxx.Yellow, 1 );
			}
		}
		else
		{
			_shownOneLapToGreenFlag = false;
		}

		// start ready

		if ( ( sessionFlags & IRacingSdkEnum.Flags.StartReady ) != 0 )
		{
			if ( !_shownStartReadyFlag )
			{
				_shownStartReadyFlag = true;

				WaveFlag( AdminBoxx.Red, 1 );
			}
		}
		else
		{
			_shownStartReadyFlag = false;
		}

		// start set

		if ( ( sessionFlags & IRacingSdkEnum.Flags.StartSet ) != 0 )
		{
			if ( !_shownStartSetFlag )
			{
				_shownStartSetFlag = true;

				WaveFlag( AdminBoxx.Yellow, 1 );
			}
		}
		else
		{
			_shownStartSetFlag = false;
		}

		// start go / green flag

		if ( ( sessionFlags & ( IRacingSdkEnum.Flags.Green | IRacingSdkEnum.Flags.StartGo ) ) != 0 )
		{
			if ( !_shownGreenFlag )
			{
				_shownGreenFlag = true;

				WaveFlag( AdminBoxx.Green, 3 );
			}
		}
		else
		{
			_shownGreenFlag = false;
		}

		// white flag

		if ( ( sessionFlags & IRacingSdkEnum.Flags.White ) != 0 )
		{
			if ( !_shownWhiteFlag )
			{
				_shownWhiteFlag = true;

				WaveFlag( AdminBoxx.White, 3 );
			}
		}
		else
		{
			_shownWhiteFlag = false;
		}

		// checkered flag

		if ( ( sessionFlags & IRacingSdkEnum.Flags.Checkered ) != 0 )
		{
			if ( !_shownCheckeredFlag )
			{
				_shownCheckeredFlag = true;

				WaveFlag( AdminBoxx.White, 5, true );
			}
		}
		else
		{
			_shownCheckeredFlag = false;
		}

		// black flag

		if ( ( sessionFlags & IRacingSdkEnum.Flags.Black ) != 0 )
		{
			if ( !_shownBlackFlag )
			{
				_shownBlackFlag = true;

				WaveFlag( AdminBoxx.Gray, 3 );
			}
		}
		else
		{
			_shownBlackFlag = false;
		}

		// blue flag

		if ( ( sessionFlags & IRacingSdkEnum.Flags.Blue ) != 0 )
		{
			if ( !_shownBlueFlag )
			{
				_shownBlueFlag = true;

				WaveFlag( AdminBoxx.Blue, 1 );
			}
		}
		else
		{
			_shownBlueFlag = false;
		}

		// red flag

		if ( ( sessionFlags & IRacingSdkEnum.Flags.Red ) != 0 )
		{
			if ( !_shownRedFlag )
			{
				_shownRedFlag = true;

				WaveFlag( AdminBoxx.Red, 3 );
			}
		}
		else
		{
			_shownRedFlag = false;
		}

		// no flag animation running - bring the steady color up to date (e.g. a caution ending turns the yellow off)
		if ( ( _wavingFlagCounter == 0 ) && ( _testCounter == 0 ) )
		{
			UpdateColors( AdminBoxx._blueNoiseLedOrder, false );
		}
	}

	private void WaveFlag( Color color, int numberOfTimes, bool checkered = false )
	{
		var app = App.Instance!;

		app.Logger.WriteLine( $"[TrophyBoxx] WaveFlag >>> (count: {numberOfTimes}, checkered: {checkered})" );

		_brightness = 1f;

		_wavingFlagState = 0;
		_wavingFlagColor = color;
		_wavingFlagCheckered = checkered;
		_wavingFlagNumberOfTimes = numberOfTimes;
		_wavingFlagCounter = 1;

		app.Logger.WriteLine( "[TrophyBoxx] <<< WaveFlag" );
	}

	// The steady color shown between flag animations - the current track condition, or dark when there is none
	private static (Color color, bool checkered) GetSteadyFlag( App app )
	{
		var sessionFlags = app.Simulator.SessionFlags;

		if ( ( sessionFlags & IRacingSdkEnum.Flags.Checkered ) != 0 )
		{
			return (AdminBoxx.White, true);
		}

		if ( ( sessionFlags & IRacingSdkEnum.Flags.Red ) != 0 )
		{
			return (AdminBoxx.Red, false);
		}

		if ( ( sessionFlags & ( IRacingSdkEnum.Flags.Caution | IRacingSdkEnum.Flags.CautionWaving ) ) != 0 )
		{
			return (AdminBoxx.Yellow, false);
		}

		if ( ( sessionFlags & IRacingSdkEnum.Flags.White ) != 0 )
		{
			return (AdminBoxx.White, false);
		}

		if ( ( sessionFlags & ( IRacingSdkEnum.Flags.Green | IRacingSdkEnum.Flags.StartGo ) ) != 0 )
		{
			return (AdminBoxx.Green, false);
		}

		return (AdminBoxx.Disabled, false);
	}

	private void UpdateColors( (int x, int y)[] pattern, bool forceUpdate )
	{
		var app = App.Instance!;

		if ( !app.Simulator.IsConnected )
		{
			// connected to the app but not to iRacing - a single green LED, like the AdminBoxx
			SetAllLEDsToColor( AdminBoxx.Disabled, pattern, forceUpdate );

			SetLEDToColor( 3, 3, AdminBoxx.Green, forceUpdate );
		}
		else
		{
			var (color, checkered) = GetSteadyFlag( app );

			SetAllLEDsToColor( color, pattern, forceUpdate, checkered, 0 );
		}
	}

	private void SetAllLEDsToColor( Color color, (int x, int y)[] pattern, bool forceUpdate, bool checkered = false, int evenOdd = 0 )
	{
		foreach ( var (x, y) in pattern )
		{
			if ( !checkered || ( ( ( x + y ) & 1 ) == evenOdd ) )
			{
				SetLEDToColor( y, x, color, forceUpdate );
			}
			else
			{
				SetLEDToColor( y, x, AdminBoxx.Disabled, forceUpdate );
			}
		}
	}

	private void SetLEDToColor( int y, int x, Color color, bool forceUpdate )
	{
		if ( forceUpdate || ( _colors[ y, x ] != color ) )
		{
			_colors[ y, x ] = color;

			using ( _lock.EnterScope() )
			{
				var coord = (y, x);

				if ( _ledUpdateHashSet.Add( coord ) )
				{
					_ledUpdateConcurrentQueue.Enqueue( coord );
				}
			}
		}
	}

	private void SendLED( int y, int x )
	{
		if ( IsConnected && !IsUpdating )
		{
			_pingCounter = 100;

			var brightness = _brightness * DataContext.DataContext.Instance.Settings.TrophyBoxxBrightness;

			var color = _colors[ y, x ] ?? AdminBoxx.Disabled;

			byte[] data =
			[
				129,
				(byte) ( y * _numColumns + x ),
				(byte) MathF.Round( color.R * brightness * 127 ),
				(byte) MathF.Round( color.G * brightness * 127 ),
				(byte) MathF.Round( color.B * brightness * 127 ),
				255
			];

			_usbSerialPortHelper.Write( data );
		}
	}

	private void RequestVersionNumber()
	{
		if ( IsConnected )
		{
			var app = App.Instance!;

			app.Logger.WriteLine( "[TrophyBoxx] Requesting version number" );

			byte[] data = [ 130, 255 ];

			_usbSerialPortHelper.Write( data );
		}
	}

	private void HandleVersionNumber( string version )
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] HandleVersionNumber >>>" );

		app.Logger.WriteLine( $"[TrophyBoxx] Version on TrophyBoxx is {version}" );

		var assembly = Assembly.GetExecutingAssembly();

		var resourceName = assembly.GetManifestResourceNames().FirstOrDefault( name => name.EndsWith( ".TrophyBoxx.code.py" ) ) ?? throw new Exception( "Could not find TrophyBoxx code.py embedded resource" );

		using var resourceStream = assembly.GetManifestResourceStream( resourceName ) ?? throw new Exception( "Could not open TrophyBoxx code.py embedded resource as a resource stream" );
		using var reader = new StreamReader( resourceStream );

		var codePy = reader.ReadToEnd();

		var match = StaticCodePyVersionRegex.Match( codePy );

		if ( !match.Success )
		{
			throw new Exception( "Could not extract version number from TrophyBoxx code.py embedded resource" );
		}

		var currentVersion = match.Groups[ "version" ].Value;

		app.Logger.WriteLine( $"[TrophyBoxx] Current version is {currentVersion}" );

		if ( version != currentVersion )
		{
			app.Logger.WriteLine( "[TrophyBoxx] Versions do not match - updating TrophyBoxx" );

			StartCodePyUpdate( codePy );
		}

		app.Logger.WriteLine( "[TrophyBoxx] <<< HandleVersionNumber" );
	}

	private void StartCodePyUpdate( string codePy )
	{
		if ( IsConnected )
		{
			var app = App.Instance!;

			app.Logger.WriteLine( "[TrophyBoxx] Starting code.py update" );

			_updatePyCurrentLine = 0;
			_updatePyLines = codePy.Split( [ "\r\n", "\r", "\n" ], StringSplitOptions.None );

			UpdateProgressPercent = 0;

			// set before the start command goes out, so no LED command can slip in between the update lines
			IsUpdating = true;

			byte[] data = [ 131, 255 ];

			_usbSerialPortHelper.Write( data );

			app.MainWindow.UpdateStatus();
		}
	}

	private void SendNextCodePyLine()
	{
		if ( IsConnected && ( _updatePyLines != null ) )
		{
			if ( _updatePyCurrentLine < _updatePyLines.Length )
			{
				var data = new byte[] { 132 }.Concat( Encoding.ASCII.GetBytes( _updatePyLines[ _updatePyCurrentLine ] ) ).Concat( new byte[] { 255 } ).ToArray();

				_usbSerialPortHelper.Write( data );

				_updatePyCurrentLine++;

				var updateProgressPercent = _updatePyCurrentLine * 100 / _updatePyLines.Length;

				if ( updateProgressPercent != UpdateProgressPercent )
				{
					UpdateProgressPercent = updateProgressPercent;

					App.Instance!.MainWindow.UpdateStatus();
				}
			}
			else
			{
				var app = App.Instance!;

				app.Logger.WriteLine( "[TrophyBoxx] Finishing code.py update" );

				byte[] data = [ 133, 255 ];

				_usbSerialPortHelper.Write( data );

				_updatePyLines = null;

				// the device reboots into the new firmware - reconnect from the page once it is back
				Disconnect();

				IsUpdating = false;

				app.MainWindow.UpdateStatus();
			}
		}
	}

	private void OnDataReceived( object? sender, string data )
	{
		var app = App.Instance!;

		app.Logger.WriteLine( $"[TrophyBoxx] OnDataReceived >>> (data: {data})" );

		var match = StaticVersionNumberRegex.Match( data );

		if ( match.Success )
		{
			HandleVersionNumber( match.Groups[ 1 ].Value );

			app.Logger.WriteLine( "[TrophyBoxx] <<< OnDataReceived (version number)" );

			return;
		}

		match = StaticNextLineRegex.Match( data );

		if ( match.Success )
		{
			SendNextCodePyLine();

			app.Logger.WriteLine( "[TrophyBoxx] <<< OnDataReceived (next line)" );

			return;
		}

		app.Logger.WriteLine( $"[TrophyBoxx] Unrecognized message: \"{data}\"" );

		app.Logger.WriteLine( "[TrophyBoxx] <<< OnDataReceived (unrecognized)" );
	}

	private void OnPortClosed( object? sender, EventArgs e )
	{
		var app = App.Instance!;

		app.Logger.WriteLine( "[TrophyBoxx] OnPortClosed >>>" );

		Disconnect();

		app.Logger.WriteLine( "[TrophyBoxx] <<< OnPortClosed" );
	}

	private void OnTimer( object? sender, EventArgs e )
	{
		if ( !IsConnected )
		{
			return;
		}

		// LED commands are held back during a firmware update, but the keep-alive must keep going - if it
		// stopped for two seconds the firmware would think the app had gone and stall the update
		if ( !IsUpdating && _ledUpdateConcurrentQueue.TryDequeue( out var coord ) )
		{
			using ( _lock.EnterScope() )
			{
				_ledUpdateHashSet.Remove( coord );
			}

			SendLED( coord.y, coord.x );
		}
		else if ( Interlocked.Decrement( ref _pingCounter ) <= 0 )
		{
			// keep-alive, so the firmware knows the app is still there
			byte[] data = [ 128, 255 ];

			_usbSerialPortHelper.Write( data );

			_pingCounter = 100;
		}
	}

	public void Tick( App app )
	{
		if ( !IsConnected )
		{
			return;
		}

		if ( _wavingFlagCounter > 0 )
		{
			if ( Interlocked.Decrement( ref _wavingFlagCounter ) == 0 )
			{
				var wavingFlagState = Interlocked.Increment( ref _wavingFlagState );

				if ( ( wavingFlagState & 1 ) == 1 )
				{
					_brightness = 1f;

					if ( wavingFlagState / 2 >= _wavingFlagNumberOfTimes )
					{
						if ( _testCounter == 0 )
						{
							UpdateColors( AdminBoxx._wavingFlagLedOrder, true );
						}
					}
					else
					{
						SetAllLEDsToColor( _wavingFlagColor, AdminBoxx._wavingFlagLedOrder, true, _wavingFlagCheckered, 0 );

						_wavingFlagCounter = 30;
					}
				}
				else
				{
					_brightness = 0.25f;

					SetAllLEDsToColor( _wavingFlagColor, AdminBoxx._wavingFlagLedOrder, true, _wavingFlagCheckered, 1 );

					_wavingFlagCounter = 30;
				}
			}
		}

		if ( _testCounter > 0 )
		{
			if ( Interlocked.Decrement( ref _testCounter ) == 0 )
			{
				switch ( Interlocked.Increment( ref _testState ) )
				{
					case 1: // one lap to green
						WaveFlag( AdminBoxx.Yellow, 1 );
						_testCounter = 120;
						break;

					case 2: // green flag
						WaveFlag( AdminBoxx.Green, 3 );
						_testCounter = 240;
						break;

					case 3: // yellow flag / caution flag
						WaveFlag( AdminBoxx.Yellow, 3 );
						_testCounter = 240;
						break;

					case 4: // one lap to green
						WaveFlag( AdminBoxx.Yellow, 1 );
						_testCounter = 120;
						break;

					case 5: // green flag
						WaveFlag( AdminBoxx.Green, 3 );
						_testCounter = 240;
						break;

					case 6: // white flag
						WaveFlag( AdminBoxx.White, 3 );
						_testCounter = 240;
						break;

					case 7: // checkered flag
						WaveFlag( AdminBoxx.White, 5, true );
						_testCounter = 360;
						break;

					case 8:
						_testCounter = 0;
						UpdateColors( AdminBoxx._blueNoiseLedOrder, false );
						break;
				}
			}
		}
	}
}
