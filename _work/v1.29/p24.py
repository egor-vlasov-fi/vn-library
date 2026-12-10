patch('MainWindow.V127.cs', [
('''        Log.Info($"TV Discover strip: {_dPool.Count} suggestion(s){(arrive ? " arrived" : "")}");''',
 '''        Log.Info($"TV Discover strip: {_dPool.Count} suggestion(s){(arrive ? " arrived" : "")}; focus was {(had is null ? "none" : System.Windows.Automation.AutomationProperties.GetName(had))}{(hadPosterFocus ? " → first poster" : "")}; now {PadNavigator.DescribeFocus(this)}");'''),
])
