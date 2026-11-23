const { withAndroidManifest } = require("@expo/config-plugins");

/**
 * Expo Config Plugin for EzWinCommand Android networking (NET-07, NET-08).
 * 1. Enables cleartext HTTP traffic on LAN (usesCleartextTraffic="true")
 *    for communication with Windows Host at http://192.168.x.x:8080.
 * 2. Idempotently declares required permissions for LAN mDNS discovery & HTTP.
 */
module.exports = function withEzWinAndroidNetwork(config) {
  return withAndroidManifest(config, async (manifestConfig) => {
    const androidManifest = manifestConfig.modResults.manifest;

    if (!androidManifest.application) {
      androidManifest.application = [{}];
    }
    const app = androidManifest.application[0];
    if (!app.$) {
      app.$ = {};
    }

    // Allow cleartext LAN HTTP communication (P0 #3)
    app.$["android:usesCleartextTraffic"] = "true";

    // Ensure uses-permission array exists
    if (!Array.isArray(androidManifest["uses-permission"])) {
      androidManifest["uses-permission"] = [];
    }

    const requiredPermissions = [
      "android.permission.INTERNET",
      "android.permission.ACCESS_NETWORK_STATE",
      "android.permission.ACCESS_WIFI_STATE",
      "android.permission.CHANGE_WIFI_MULTICAST_STATE",
    ];

    for (const perm of requiredPermissions) {
      const exists = androidManifest["uses-permission"].some(
        (p) => p && p.$ && p.$["android:name"] === perm
      );
      if (!exists) {
        androidManifest["uses-permission"].push({
          $: { "android:name": perm },
        });
      }
    }

    return manifestConfig;
  });
};
