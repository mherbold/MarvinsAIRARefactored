
using System.Windows;

using UserControl = System.Windows.Controls.UserControl;

namespace MarvinsAIRARefactored.Pages;

public partial class TrophyBoxxPage : UserControl
{
	public TrophyBoxxPage()
	{
		InitializeComponent();
	}

	#region User Control Events

	private void ConnectToTrophyBoxx_MairaSwitch_Toggled( object sender, EventArgs e )
	{
		var app = App.Instance!;

		if ( ConnectToTrophyBoxx_MairaSwitch.IsOn )
		{
			if ( !app.TrophyBoxx.IsConnected )
			{
				app.TrophyBoxx.Connect();
			}
		}
		else
		{
			if ( app.TrophyBoxx.IsConnected )
			{
				app.TrophyBoxx.Disconnect();
			}
		}
	}

	private void Brightness_ValueChanged( float newValue )
	{
		var app = App.Instance!;

		app.TrophyBoxx.ResendAllLEDs();
	}

	private void Test_Click( object sender, RoutedEventArgs e )
	{
		var app = App.Instance!;

		app.TrophyBoxx.StartTestCycle();
	}

	private void RetryDevice_MairaButton_Click( object sender, RoutedEventArgs e )
	{
		var app = App.Instance!;

		app.TrophyBoxx.RetryDevice();
	}

	#endregion
}
