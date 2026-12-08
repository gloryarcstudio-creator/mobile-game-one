// Unity Ads напрямую, без медиации AdMob: rewarded и interstitial через родной Android SDK Unity Ads.
// Отдельный пакет Unity не нужен: SDK (com.unity3d.ads:unity-ads) уже попадает в сборку вместе с адаптером медиации
// com.google.ads.mobile.mediation.unity, а второй экземпляр из пакета Advertisement дал бы дубли классов. Поэтому вызовы идут
// через JNI. Включается выбором ads_provider = "unity" (см. Runtime/AdPolicy.cs), согласие и окно UMP остаются в AdMobAds.
// Плейсменты — из SdkIds или удалённого конфига. Новый кабинет Unity создаёт только bidding-плейсменты (BP_…); отдаёт ли
// Unity по ним рекламу без медиации, документация не говорит — это видно по строке ошибки в окне диагностики.
// На iOS этого пути нет.
using System;
using UnityEngine;
using UnityEngine.Scripting;

namespace CatExorcist.Integrations
{
#if UNITY_ANDROID
    sealed class UnityAdsDirect
    {
        const string SdkClass = "com.unity3d.ads.UnityAds";

        readonly string gameId, rewardedUnit, interUnit;
        readonly bool testMode;
        AndroidJavaClass sdk;
        AndroidJavaObject activity;
        Action onReady;
        bool started, inited, showing;
        bool rewardedLoaded, rewardedLoading, interLoaded, interLoading;
        int initRetry, rewardedRetry, interRetry;
        string version = "?";
        // слушатели держим в полях, пока SDK может их вызвать
        AndroidJavaProxy initListener, rewardedLoadListener, interLoadListener, showListener;

        public string LastError { get; private set; } = "";

        public UnityAdsDirect(string gameId, string rewardedUnit, string interUnit, bool testMode)
        {
            this.gameId = gameId; this.rewardedUnit = rewardedUnit; this.interUnit = interUnit; this.testMode = testMode;
        }

        /// <summary>Есть ли SDK Unity Ads в сборке (он приходит с адаптером медиации).</summary>
        public static bool Available()
        {
            try { using (new AndroidJavaClass(SdkClass)) return true; }
            catch (Exception) { return false; }
        }

        public string Status =>
            "init=" + (inited ? "ok" : started ? "pending" : "no") + " sdk=" + version + " unit=" + rewardedUnit
            + " rewarded=" + (RewardedReady ? "ready" : rewardedLoading ? "loading" : "none")
            + " inter=" + (InterstitialReady ? "ready" : interLoading ? "loading" : "none");

        void Fail(string where, string msg)
        {
            LastError = where + ": " + msg;
            Debug.LogWarning("Unity Ads " + LastError);
        }

        void Clear(string where) { if (LastError.StartsWith(where, StringComparison.Ordinal)) LastError = ""; }

        /// <summary>Запуск SDK. gdprConsent: согласие игрока из ЕЭЗ на персональную рекламу, null — не передаём
        /// (тогда Unity Ads решает сама: читает строку TCF или показывает своё окно). Бросает исключение, если SDK нет.</summary>
        public void Start(bool? gdprConsent, Action ready)
        {
            if (started) { ready?.Invoke(); return; }
            Delay.Ensure();
            var cls = new AndroidJavaClass(SdkClass);
            using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer")) activity = up.GetStatic<AndroidJavaObject>("currentActivity");
            sdk = cls;
            started = true; onReady = ready;
            try { version = sdk.CallStatic<string>("getVersion") ?? "?"; } catch (Exception e) { Debug.LogException(e); }
            if (testMode) Debug.Log("Unity Ads: test mode");
            SetGdprConsent(gdprConsent);
            Initialize();
        }

        void Initialize()
        {
            initListener = new InitListener(
                () => { inited = true; initRetry = 0; Clear("init"); LoadRewarded(); LoadInter(); FireReady(); },
                (code, msg) =>
                {
                    Fail("init", code + " " + msg);
                    FireReady(); // игра не ждёт рекламу
                    if (initRetry < 5) Delay.Retry(ref initRetry, Initialize);
                });
            try { sdk.CallStatic("initialize", activity, gameId, testMode, initListener); }
            catch (Exception e) { Fail("init", e.Message); FireReady(); }
        }

        void FireReady() { var cb = onReady; onReady = null; cb?.Invoke(); }

        /// <summary>Согласие по GDPR (Developer Consent API: MetaData gdpr.consent). Можно менять и после запуска.</summary>
        public void SetGdprConsent(bool? consent)
        {
            if (consent == null || activity == null) return;
            try
            {
                using (var md = new AndroidJavaObject("com.unity3d.ads.metadata.MetaData", activity))
                    if (md.Call<bool>("set", "gdpr.consent", consent.Value)) md.Call("commit");
            }
            catch (Exception e) { Fail("consent", e.Message); }
        }

        // ---------------- загрузка
        void Load(string unit, string where, out AndroidJavaProxy keep, Action<bool> done)
        {
            var l = new LoadListener(
                () => { Clear(where); done(true); },
                (code, msg) => { Fail(where, code + " " + msg); done(false); });
            keep = l;
            try
            {
                using (var options = new AndroidJavaObject("com.unity3d.ads.UnityAdsLoadOptions"))
                    sdk.CallStatic("load", unit, options, l);
            }
            catch (Exception e) { Fail(where, e.Message); done(false); }
        }

        void LoadRewarded()
        {
            if (!inited || rewardedLoading || rewardedLoaded || string.IsNullOrEmpty(rewardedUnit)) return;
            rewardedLoading = true;
            Load(rewardedUnit, "rewarded load", out rewardedLoadListener, ok =>
            {
                rewardedLoading = false; rewardedLoaded = ok;
                if (ok) rewardedRetry = 0; else Delay.Retry(ref rewardedRetry, LoadRewarded);
            });
        }

        void LoadInter()
        {
            if (!inited || interLoading || interLoaded || string.IsNullOrEmpty(interUnit)) return;
            interLoading = true;
            Load(interUnit, "inter load", out interLoadListener, ok =>
            {
                interLoading = false; interLoaded = ok;
                if (ok) interRetry = 0; else Delay.Retry(ref interRetry, LoadInter);
            });
        }

        // ---------------- показ
        public bool RewardedReady => inited && rewardedLoaded && !showing;
        public bool InterstitialReady => inited && interLoaded && !showing;

        /// <summary>done(true) — ролик досмотрен до конца.</summary>
        public void ShowRewarded(Action<bool> done)
        {
            if (!RewardedReady) { done(false); LoadRewarded(); return; }
            rewardedLoaded = false;
            Show(rewardedUnit, "rewarded show", completed => { done(completed); LoadRewarded(); });
        }

        public void ShowInterstitial(Action closed)
        {
            if (!InterstitialReady) { closed?.Invoke(); LoadInter(); return; }
            interLoaded = false;
            Show(interUnit, "inter show", _ => { closed?.Invoke(); LoadInter(); });
        }

        void Show(string unit, string where, Action<bool> done)
        {
            showing = true;
            bool finished = false;
            Action<bool> onFocus = null;
            void Finish(bool completed)
            {
                if (finished) return;
                finished = true; showing = false;
                Application.focusChanged -= onFocus;
                done(completed);
            }
            // Страховка: игра вернулась на экран, а SDK так и не сообщил, чем кончился показ. Без неё игра осталась бы на паузе.
            onFocus = focused =>
            {
                if (!focused || finished) return;
                Delay.Run(5f, () => { if (!finished) { Fail(where, "no callback from SDK"); Finish(false); } });
            };
            Application.focusChanged += onFocus;
            showListener = new ShowListener(
                completed => { Clear(where); Finish(completed); },
                (code, msg) => { Fail(where, code + " " + msg); Finish(false); });
            try
            {
                using (var options = new AndroidJavaObject("com.unity3d.ads.UnityAdsShowOptions"))
                    sdk.CallStatic("show", activity, unit, options, showListener);
            }
            catch (Exception e) { Fail(where, e.Message); Finish(false); }
        }

        // ---------------- слушатели SDK. Методы вызывает Java по имени из своих потоков, поэтому всё уходит в главный поток.
        static string Code(AndroidJavaObject e)
        {
            try { return e != null ? e.Call<string>("name") : ""; }
            catch (Exception) { return "?"; }
        }

        [Preserve]
        sealed class InitListener : AndroidJavaProxy
        {
            readonly Action ok; readonly Action<string, string> fail;
            public InitListener(Action ok, Action<string, string> fail) : base("com.unity3d.ads.IUnityAdsInitializationListener") { this.ok = ok; this.fail = fail; }
            [Preserve] public void onInitializationComplete() => Delay.Post(ok);
            [Preserve] public void onInitializationFailed(AndroidJavaObject error, string message) { var c = Code(error); Delay.Post(() => fail(c, message ?? "")); }
        }

        [Preserve]
        sealed class LoadListener : AndroidJavaProxy
        {
            readonly Action ok; readonly Action<string, string> fail;
            public LoadListener(Action ok, Action<string, string> fail) : base("com.unity3d.ads.IUnityAdsLoadListener") { this.ok = ok; this.fail = fail; }
            [Preserve] public void onUnityAdsAdLoaded(string placementId) => Delay.Post(ok);
            [Preserve] public void onUnityAdsFailedToLoad(string placementId, AndroidJavaObject error, string message) { var c = Code(error); Delay.Post(() => fail(c, message ?? "")); }
        }

        [Preserve]
        sealed class ShowListener : AndroidJavaProxy
        {
            readonly Action<bool> done; readonly Action<string, string> fail;
            public ShowListener(Action<bool> done, Action<string, string> fail) : base("com.unity3d.ads.IUnityAdsShowListener") { this.done = done; this.fail = fail; }
            [Preserve] public void onUnityAdsShowFailure(string placementId, AndroidJavaObject error, string message) { var c = Code(error); Delay.Post(() => fail(c, message ?? "")); }
            [Preserve] public void onUnityAdsShowStart(string placementId) { }
            [Preserve] public void onUnityAdsShowClick(string placementId) { }
            [Preserve] public void onUnityAdsShowComplete(string placementId, AndroidJavaObject state) { bool completed = Code(state) == "COMPLETED"; Delay.Post(() => done(completed)); }
        }
    }
#else
    /// <summary>Вне Android прямого пути Unity Ads нет: реклама идёт через AdMob.</summary>
    sealed class UnityAdsDirect
    {
        public UnityAdsDirect(string gameId, string rewardedUnit, string interUnit, bool testMode) { }
        public static bool Available() => false;
        public string Status => "init=no";
        public string LastError => "";
        public void Start(bool? gdprConsent, Action ready) => throw new NotSupportedException();
        public void SetGdprConsent(bool? consent) { }
        public bool RewardedReady => false;
        public bool InterstitialReady => false;
        public void ShowRewarded(Action<bool> done) => done(false);
        public void ShowInterstitial(Action closed) => closed?.Invoke();
    }
#endif
}
