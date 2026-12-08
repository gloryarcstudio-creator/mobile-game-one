using System;
using System.Collections.Generic;
using UnityEngine;

namespace CatExorcist.Integrations
{
    /// <summary>Отложенный вызов без корутин в чужих объектах (повторная загрузка рекламы и т. п.)
    /// и передача вызова из чужого потока в главный поток Unity.</summary>
    sealed class Delay : MonoBehaviour
    {
        static Delay inst;
        static readonly List<Action> posted = new List<Action>();
        static volatile bool hasPosted;

        /// <summary>Создаёт объект-исполнитель. Вызывать из главного потока до первого Post.</summary>
        public static void Ensure()
        {
            if (inst == null) { var go = new GameObject("ce-delay"); DontDestroyOnLoad(go); inst = go.AddComponent<Delay>(); }
        }

        public static void Run(float secs, Action a)
        {
            Ensure();
            inst.StartCoroutine(inst.Wait(secs, a));
        }
        System.Collections.IEnumerator Wait(float s, Action a) { yield return new WaitForSecondsRealtime(s); a?.Invoke(); }

        /// <summary>Повтор загрузки с паузой 2, 4 … 64 с.</summary>
        public static void Retry(ref int attempt, Action load)
        {
            attempt = Math.Min(attempt + 1, 6);
            Run((float)Math.Pow(2, attempt), load);
        }

        /// <summary>Выполнить в главном потоке в ближайшем кадре. Можно звать из любого потока (ответы SDK приходят из потоков Android).</summary>
        public static void Post(Action a)
        {
            if (a == null) return;
            lock (posted) { posted.Add(a); hasPosted = true; }
        }

        void Update()
        {
            if (!hasPosted) return;
            Action[] batch;
            lock (posted) { batch = posted.ToArray(); posted.Clear(); hasPosted = false; }
            foreach (var a in batch)
                try { a(); } catch (Exception e) { Debug.LogException(e); }
        }
    }
}
