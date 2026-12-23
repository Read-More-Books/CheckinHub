using Android.App;
using Android.Content.PM;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]
[assembly: UsesPermission(Android.Manifest.Permission.AccessNetworkState)]
[assembly: UsesPermission("android.permission.REQUEST_INSTALL_PACKAGES")]
[assembly: Application(
    AllowBackup = false,
    Label = "CheckinHub",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher_round",
    UsesCleartextTraffic = false)]
