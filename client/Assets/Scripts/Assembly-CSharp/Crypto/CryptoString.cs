using System;
using System.Text;
using UnityEngine;

namespace Crypto
{
	[Serializable]
	public class CryptoString : IEquatable<CryptoString>
	{
		[SerializeField]
		private int cryptoKey;

		[SerializeField]
		private int[] hiddenValue;

		// Lightweight serialized consistency tag. This is tamper telemetry, not
		// a cryptographic secret; client memory can still be modified by an attacker.
		[SerializeField]
		private int integrityTag;

		[SerializeField]
		private bool integrityInitialized;

		private CryptoString(string value)
		{
			SetValue(value);
		}

		public void SetValue(string value)
		{
			System.Random random = new System.Random();
			cryptoKey = random.Next(-500, 500);
			hiddenValue = Encrypt(value ?? string.Empty, cryptoKey);
			integrityTag = CalculateIntegrityTag(hiddenValue, cryptoKey);
			integrityInitialized = true;
		}

		public static int[] Encrypt(string text, int key)
		{
			if (text == null) text = string.Empty;
			int[] array = new int[text.Length];
			for (int i = 0; i < text.Length; i++)
			{
				array[i] = text[i] + key + i;
			}
			return array;
		}

		public static string Decrypt(int[] value, int key)
		{
			if (value == null || value.Length == 0) return string.Empty;
			StringBuilder text = new StringBuilder(value.Length);
			for (int i = 0; i < value.Length; i++)
			{
				text.Append((char)(value[i] - key - i));
			}
			return text.ToString();
		}

		private string GetValue()
		{
			string result = string.Empty;
			if (hiddenValue != null && hiddenValue.Length != 0)
			{
				result = Decrypt(hiddenValue, cryptoKey);
			}
			int currentTag = CalculateIntegrityTag(hiddenValue, cryptoKey);
			if (!integrityInitialized)
			{
				// One-time migration for values serialized before the integrity tag existed.
				integrityTag = currentTag;
				integrityInitialized = true;
			}
			else if (integrityTag != currentTag)
			{
				CryptoDetector.Detected();
			}
			return result;
		}

		private static int CalculateIntegrityTag(int[] value, int key)
		{
			unchecked
			{
				int hash = CryptoIntegrityTag.Start;
				hash = CryptoIntegrityTag.Add(hash, key);
				hash = CryptoIntegrityTag.Add(hash, value == null ? -1 : value.Length);
				if (value != null)
				{
					for (int i = 0; i < value.Length; i++)
						hash = CryptoIntegrityTag.Add(hash, value[i]);
				}
				return hash;
			}
		}

		public override bool Equals(object obj)
		{
			if (!(obj is CryptoString))
			{
				return false;
			}
			return Equals((CryptoString)obj);
		}

		public bool Equals(CryptoString obj)
		{
			return !ReferenceEquals(obj, null) && GetValue() == obj.GetValue();
		}

		public override int GetHashCode()
		{
			return GetValue().GetHashCode();
		}

		public override string ToString()
		{
			return GetValue().ToString();
		}

		public static implicit operator CryptoString(string value)
		{
			return new CryptoString(value);
		}

		public static implicit operator string(CryptoString value)
		{
			if (value == null)
			{
				value = new CryptoString(string.Empty);
			}
			return value.GetValue();
		}
	}
}
