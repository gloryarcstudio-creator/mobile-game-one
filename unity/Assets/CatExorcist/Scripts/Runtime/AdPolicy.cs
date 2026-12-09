// Когда можно показать interstitial. Все пороги — ключи удалённого конфига (Firebase Remote Config / A/B Testing),
// чтобы гонять тесты частоты из плана: «ARPDAU растёт, D1 и D7 падают не больше чем на 1 п.п.».
// Правила по умолчанию — из анализа рынка для гибридной игры: новичков не трогаем, платящим не показываем,
// только на естественных паузах, не сразу после rewarded. Платящим — никогда, это не настраивается.
using System.Collections.Generic;
using UnityEngine;

namespace CatExorcist
{
    public static class AdPolicy
    {
        public static readonly Dictionary<string, object> Defaults = new Dictionary<string, object>
        {
            ["ads_inter_enabled"] = true,
            ["ads_inter_min_hours_since_install"] = 0.0,  // задержка после установки выключена (было 24 ч); новичков бережёт порог по дому
            ["ads_inter_min_house"] = 5.0,               // и не раньше 5-го дома
            ["ads_inter_interval_sec"] = 120.0,          // пауза между показами
            ["ads_inter_daily_cap"] = 6.0,
            ["ads_inter_after_rewarded_sec"] = 180.0,    // не мешаем тем, кто сам смотрит rewarded
            ["ads_inter_rooms_between"] = 3.0,           // показ только после каждой N-й очищенной комнаты
            ["ab_group"] = "control",                    // метка группы A/B для аналитики
            ["ads_provider"] = "unity",                  // "unity" — Unity Ads напрямую (Android), "admob" — AdMob с медиацией
            ["ads_unity_rewarded"] = "",                 // свои плейсменты Unity Ads вместо вписанных в SdkIds (пусто — из SdkIds)
            ["ads_unity_interstitial"] = "",
        };

        const string ProviderKey = "ce_ads_provider", TestKey = "ce_test_ads";
        const string UnityRewardedKey = "ce_unity_rewarded", UnityInterKey = "ce_unity_inter";

        /// <summary>Плейсменты Unity Ads из удалённого конфига, сохранённые в прошлом запуске (пусто — брать из SdkIds).</summary>
        public static string UnityRewarded(string def) => Saved(UnityRewardedKey, def);
        public static string UnityInterstitial(string def) => Saved(UnityInterKey, def);
        static string Saved(string key, string def) { var v = PlayerPrefs.GetString(key, "").Trim(); return v.Length > 0 ? v : def; }

        /// <summary>Через кого показывать рекламу в этом запуске. Удалённый конфиг приходит позже, чем стартует реклама,
        /// поэтому берём значение, сохранённое в прошлом запуске: смена ads_provider срабатывает со второго запуска.</summary>
        public static string Provider => PlayerPrefs.GetString(ProviderKey, "unity") == "admob" ? "admob" : "unity";

        public static void OnConfigFetched()
        {
            var c = Services.Config;
            if (c == null) return;
            PlayerPrefs.SetString(ProviderKey, c.Text("ads_provider", "unity") == "admob" ? "admob" : "unity");
            PlayerPrefs.SetString(UnityRewardedKey, c.Text("ads_unity_rewarded", "") ?? "");
            PlayerPrefs.SetString(UnityInterKey, c.Text("ads_unity_interstitial", "") ?? "");
        }

        /// <summary>Устройство команды: только тестовая реклама, чтобы свои показы и клики не попадали в рекламные сети
        /// (за клики по своей рекламе AdMob блокирует аккаунт). Включается в окне диагностики, действует после перезапуска.</summary>
        public static bool TestAds
        {
            get => PlayerPrefs.GetInt(TestKey, 0) == 1;
            set { PlayerPrefs.SetInt(TestKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        static float lastInterAt = -9999, lastRewardedAt = -9999;
        static int roomsSince;
        const string CapKey = "ce_inter_day", CapCount = "ce_inter_count";

        public static void OnRewardedShown() => lastRewardedAt = Time.realtimeSinceStartup;

        public static bool CanShowInterstitial(Core.Game g, string where)
        {
            var c = Services.Config;
            if (c == null || g == null) return false;
            if (!c.Flag("ads_inter_enabled", true)) return false;
            if (g.S.NoAds || g.VipActive) return false;
            // Жёсткое правило, не управляется конфигом: после любой покупки interstitial не показываем никогда
            // (на это опирается политика конфиденциальности на protekgames.com).
            if (g.S.Purchases > 0) return false;
            if (g.S.Tut < 9) return false;
            double hours = (g.Now - g.S.FirstLaunch) / 3600000.0;
            if (hours < c.Number("ads_inter_min_hours_since_install", 0)) return false;
            if (g.S.MaxHouse < c.Number("ads_inter_min_house", 5)) return false;
            if (where == "room_clear" && ++roomsSince < c.Number("ads_inter_rooms_between", 3)) return false;
            float now = Time.realtimeSinceStartup;
            if (now - lastInterAt < c.Number("ads_inter_interval_sec", 120)) return false;
            if (now - lastRewardedAt < c.Number("ads_inter_after_rewarded_sec", 180)) return false;
            string today = System.DateTime.Now.ToString("yyyy-MM-dd");
            if (PlayerPrefs.GetString(CapKey, "") != today) { PlayerPrefs.SetString(CapKey, today); PlayerPrefs.SetInt(CapCount, 0); }
            if (PlayerPrefs.GetInt(CapCount, 0) >= c.Number("ads_inter_daily_cap", 6)) return false;
            return Services.Ads != null && Services.Ads.InterstitialReady;
        }

        public static void OnInterstitialShown()
        {
            lastInterAt = Time.realtimeSinceStartup;
            roomsSince = 0;
            PlayerPrefs.SetInt(CapCount, PlayerPrefs.GetInt(CapCount, 0) + 1);
        }
    }
}
