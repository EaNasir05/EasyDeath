using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Types the analyzer tests read through reflection. Each one exists for a precise case: keep them small,
// and update AnalyzerTests when one changes.
namespace ClassDiagramGenerator.Tests.Fixtures
{
    /// <summary>Something that can be hurt.</summary>
    public interface IDamageable
    {
        void TakeDamage(int amount);
    }

    public enum Faction
    {
        Player,
        Enemy,
        Neutral
    }

    public abstract class Unit : MonoBehaviour, IDamageable
    {
        [SerializeField] private float speed;
        protected int health;
        public static int Count;

        public event Action<Unit> Died;

        public Faction Faction { get; private set; }

        public abstract void Attack();

        public void TakeDamage(int amount)
        {
            health -= amount;
            if (health <= 0)
                Died?.Invoke(this);
        }

        void Update()
        {
            speed += 0f;
        }
    }

    public sealed class Soldier : Unit
    {
        public List<Weapon> weapons = new List<Weapon>();
        private Dictionary<string, DamageInfo> _hits = new Dictionary<string, DamageInfo>();

        public int HitCount => _hits.Count;

        public override void Attack()
        {
            var weapon = GetComponent<Weapon>();
            weapon.Fire();
            Squad.Register(this);
            TakeDamage(0); // Inherited from Unit: the inheritance arrow already says it.
        }

        private IEnumerator Patrol()
        {
            yield return null;
            Radar.Ping(); // Inside an iterator: the compiler moves this code into a hidden nested type.
        }
    }

    public class Weapon : MonoBehaviour
    {
        public void Fire() { }
        public void Init() { }
    }

    public static class Squad
    {
        public static void Register(Unit unit) { }
    }

    public static class Radar
    {
        public static void Ping() { }
    }

    public struct DamageInfo
    {
        public int Amount;
        public Unit Source;
    }

    public class Repository<T> where T : class
    {
        public List<T> Items = new List<T>();

        public T Find(Func<T, bool> predicate)
        {
            return null;
        }
    }

    /// <summary>Also has an Init method: a call to Weapon.Init must never link here.</summary>
    public class Bystander
    {
        public void Init() { }
    }

    public class Armory
    {
        private readonly Weapon _spare;

        public Armory(Weapon spare)
        {
            _spare = spare;
        }

        public void Prepare()
        {
            _spare.Init();
        }
    }
}
