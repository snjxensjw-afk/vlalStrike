using System;
using System.Security.Cryptography;
using UnityEngine;

namespace Crypto
{
    /// <summary>
    /// Lightweight consistency tags for serialized obfuscated values.
    /// These tags detect accidental/simple field edits; they are not MACs and
    /// cannot make client memory authoritative or secret.
    /// </summary>
    internal static class CryptoIntegrityTag
    {
        private static readonly RandomNumberGenerator Generator = RandomNumberGenerator.Create();
        private static readonly object RandomLock = new object();

        internal static int RandomInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive)
                throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            byte[] bytes = new byte[4];
            uint sample;
            lock (RandomLock)
            {
                Generator.GetBytes(bytes);
                sample = BitConverter.ToUInt32(bytes, 0);
            }
            return minInclusive + (int)(sample % (uint)(maxExclusive - minInclusive));
        }

        internal static int Start
        {
            get { return unchecked((int)2166136261); }
        }

        internal static int Add(int hash, int value)
        {
            unchecked { return (hash ^ value) * 16777619; }
        }

        internal static int Add(int hash, bool value)
        {
            return Add(hash, value ? 1 : 0);
        }

        internal static int Add(int hash, float value)
        {
            return Add(hash, value.GetHashCode());
        }

        internal static int Add(int hash, Vector2 value)
        {
            hash = Add(hash, value.x);
            return Add(hash, value.y);
        }

        internal static int Add(int hash, Vector3 value)
        {
            hash = Add(hash, value.x);
            hash = Add(hash, value.y);
            return Add(hash, value.z);
        }
    }
}
