using System;
using System.Collections.Generic;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class NetPlayers : MonoBehaviour
{
	private struct RemoteSample
	{
		public float Time;
		public Vector3 Pos;
		public float Yaw;
		public float Pitch;
		public byte Flags;
	}

	private sealed class Remote
	{
		public ushort Id;
		public GameObject Root;
		public PlayerSkin Skin;
		public Vector3 Position;
		public float Yaw;
		public float Pitch;
		public bool Alive = true;
		public bool Zombie;
		public int WeaponSlot = -1;
		public int WeaponId = -1;
		public int WeaponSkinId;
		public int SkinId;
		public byte Team;
		public int Health;
		public int MaxHealth;

		public readonly RemoteSample[] Samples = new RemoteSample[32];
		public int SampleStart;
		public int SampleCount;

		public void ClearSamples()
		{
			SampleStart = 0;
			SampleCount = 0;
		}

		public void AddSample(RemoteSample sample)
		{
			int capacity = Samples.Length;
			if (SampleCount < capacity)
			{
				Samples[(SampleStart + SampleCount) % capacity] = sample;
				SampleCount++;
			}
			else
			{
				Samples[(SampleStart + SampleCount) % capacity] = sample;
				SampleStart = (SampleStart + 1) % capacity;
			}
		}

		public RemoteSample GetSample(int index)
		{
			return Samples[(SampleStart + index) % Samples.Length];
		}
	}

	private struct InputSample
	{
		public uint Seq;
		public Vector3 Pos;
		public float Yaw;
		public float Pitch;
		public float Time;
	}

	private sealed class Tracer
	{
		public GameObject Root;
		public LineRenderer Line;
		public float EndTime;
	}

	private const float InputInterval = 1f / 30f;
	private const float AmmoQueryInterval = 0.2f;
	private const float RemoteDelay = 0.1f;
	private const float MaxExtrapolation = 0.15f;
	private const float HardSnapDistance = 2f;
	private const float SmoothDistance = 0.25f;
	private const float RemoteTeleportDistance = 4f;
	private const int HistoryCapacity = 120;
	private const int MaxTracers = 24;

	public static NetPlayers Instance { get; private set; }

	private readonly Dictionary<ushort, Remote> _remotes = new Dictionary<ushort, Remote>();
	private PlayerInput _local;
	private GameObject _prefab;
	private float _nextSend;
	private float _nextAmmoQuery;
	private float _lastInputAt;
	private uint _seq = 1;
	private int _lastHealth = -1;
	private Vector3 _lastServerPos = new Vector3(float.MaxValue, 0f, 0f);
	private Vector3 _lastCorrectionPos = new Vector3(float.MaxValue, 0f, 0f);
	private float _nextPosLog;
	private int _lastBlue = -1;
	private int _lastRed = -1;
	private int _lastTimerSec = -1;
	private byte _lastRoundState = 255;
	private float _nextScoreAt;
	private readonly HashSet<ushort> _weaponLogged = new HashSet<ushort>();

	private readonly InputSample[] _history = new InputSample[HistoryCapacity];
	private int _historyStart;
	private int _historyCount;

	private Vector3 _corrOffset;
	private float _corrYawDelta;
	private float _corrPitchDelta;
	private float _corrRemaining;
	private bool _corrActive;
	private uint _lastAckSeq;

	private readonly List<Tracer> _tracers = new List<Tracer>();
	private Material _tracerMaterial;
	private bool _tracerMaterialTried;

	private void Awake()
	{
		Instance = this;
		UnityEngine.Object.DontDestroyOnLoad(base.gameObject);
	}

	private void OnLevelWasLoaded(int level)
	{
		ClearRemotes();
		_local = null;
		_lastHealth = -1;
		_lastServerPos = new Vector3(float.MaxValue, 0f, 0f);
		_lastCorrectionPos = new Vector3(float.MaxValue, 0f, 0f);
		_lastBlue = -1;
		_lastRed = -1;
		_lastTimerSec = -1;
		_lastRoundState = 255;
		_lastInputAt = 0f;
		ClearHistory();
		StopCorrection();
	}

	private void OnDestroy()
	{
		if (Instance == this)
		{
			Instance = null;
		}
		ClearRemotes();
		if (_tracerMaterial != null)
		{
			UnityEngine.Object.Destroy(_tracerMaterial);
			_tracerMaterial = null;
		}
	}

	public void ClearRemotes()
	{
		foreach (Remote r in _remotes.Values)
		{
			if (r.Root != null)
			{
				UnityEngine.Object.Destroy(r.Root);
			}
		}
		_remotes.Clear();
	}

	private void Update()
	{
		NetClient client = NetClient.Instance;
		if (client == null || !client.IsReady || client.LocalSession || client.RoomId < 0)
		{
			StopCorrection();
			return;
		}

		EnsureLocal();
		if (_local == null)
		{
			return;
		}

		float now = Time.unscaledTime;
		if (now >= _nextAmmoQuery)
		{
			_nextAmmoQuery = now + AmmoQueryInterval;
			client.SendWeaponQuery();
		}

		if (now < _nextSend)
		{
			return;
		}

		float dt = _lastInputAt > 0f ? now - _lastInputAt : InputInterval;
		_lastInputAt = now;
		_nextSend = now + InputInterval;
		byte dtTicks = (byte)Mathf.Clamp(Mathf.RoundToInt(dt * 60f), 1, 4);

		Vector2 move = _local.MoveAxis;
		float yaw = _local.FPCamera != null ? _local.FPCamera.Yaw : 0f;
		float pitch = _local.FPCamera != null ? _local.FPCamera.Pitch : 0f;

		byte buttons = 0;
		if (_local.IsJump)
		{
			buttons |= NetProtocol.BtnJump;
		}
		if (_local.PlayerWeapon != null)
		{
			if (_local.PlayerWeapon.isFire)
			{
				buttons |= NetProtocol.BtnFire;
			}
			if (_local.PlayerWeapon.isReload)
			{
				buttons |= NetProtocol.BtnReload;
			}
		}

		uint seq = _seq++;
		client.SendInput(seq, dtTicks, move.x, move.y, yaw, pitch, buttons);
		PushHistory(seq, _local.transform.position, yaw, pitch);
	}

	private void LateUpdate()
	{
		UpdateLocalCorrection();
		RenderRemotes();
		UpdateTracers();
	}

	private void EnsureLocal()
	{
		if (_local != null)
		{
			return;
		}
		try
		{
			ControllerManager controller = GameManager.GetController();
			if (controller != null)
			{
				_local = controller.PlayerInput;
			}
		}
		catch (Exception)
		{
			_local = null;
		}
		if (_local != null)
		{
			_lastHealth = -1;
			_lastServerPos = new Vector3(float.MaxValue, 0f, 0f);
			_lastCorrectionPos = new Vector3(float.MaxValue, 0f, 0f);
			Debug.Log("[Net] local input ready pos=" + _local.transform.position);
		}
	}

	private void PushHistory(uint seq, Vector3 pos, float yaw, float pitch)
	{
		int capacity = HistoryCapacity;
		if (_historyCount < capacity)
		{
			_history[(_historyStart + _historyCount) % capacity] = new InputSample
			{
				Seq = seq,
				Pos = pos,
				Yaw = yaw,
				Pitch = pitch,
				Time = Time.unscaledTime
			};
			_historyCount++;
		}
		else
		{
			_history[_historyStart] = new InputSample
			{
				Seq = seq,
				Pos = pos,
				Yaw = yaw,
				Pitch = pitch,
				Time = Time.unscaledTime
			};
			_historyStart = (_historyStart + 1) % capacity;
		}
	}

	private void ClearHistory()
	{
		_historyStart = 0;
		_historyCount = 0;
	}

	private void PruneHistory(uint ack)
	{
		int capacity = HistoryCapacity;
		while (_historyCount > 0 && _history[_historyStart].Seq <= ack)
		{
			_historyStart = (_historyStart + 1) % capacity;
			_historyCount--;
		}
	}

	private bool TryGetHistory(uint ack, out InputSample sample)
	{
		sample = default(InputSample);
		int capacity = HistoryCapacity;
		for (int i = _historyCount - 1; i >= 0; i--)
		{
			InputSample s = _history[(_historyStart + i) % capacity];
			if (s.Seq <= ack)
			{
				sample = s;
				return true;
			}
		}
		return false;
	}

	private void StopCorrection()
	{
		_corrActive = false;
		_corrOffset = Vector3.zero;
		_corrYawDelta = 0f;
		_corrPitchDelta = 0f;
		_corrRemaining = 0f;
	}

	/// <summary>
	/// Server position/angle at an acknowledged input. The error is measured
	/// against the local position when that input was sent, so movement made
	/// after the ack is not dragged backwards.
	/// </summary>
	public void OnCorrection(Vector3 pos, float yaw, bool hasPitch, float pitch, bool hasAck, uint ack)
	{
		NetClient client = NetClient.Instance;
		if (client == null || client.LocalSession || client.RoomId < 0)
		{
			return;
		}
		EnsureLocal();
		if (_local == null)
		{
			return;
		}
		try
		{
			if (hasAck && ack != 0 && ack <= _lastAckSeq)
			{
				return;
			}
			Vector3 before = _local.transform.position;
			InputSample positionRef = default(InputSample);
			InputSample angleRef = default(InputSample);
			bool hasAngleRef = hasAck && ack != 0 && TryGetHistory(ack, out angleRef);
			bool hasPositionRef = hasAngleRef;
			if (hasPositionRef)
			{
				InputSample after;
				positionRef = TryGetHistory(ack + 1, out after) ? after : angleRef;
			}
			if (hasAck)
			{
				PruneHistory(ack);
			}
			if (hasAck && ack != 0)
			{
				_lastAckSeq = ack;
			}

			Vector3 error = hasPositionRef ? (pos - positionRef.Pos) : (pos - before);
			float yawError = hasAngleRef
				? Mathf.DeltaAngle(angleRef.Yaw, yaw)
				: Mathf.DeltaAngle(_local.FPCamera != null ? _local.FPCamera.Yaw : yaw, yaw);
			float pitchError = 0f;
			if (hasPitch)
			{
				pitchError = pitch - (hasAngleRef ? angleRef.Pitch : _local.FPCamera != null ? _local.FPCamera.Pitch : pitch);
			}

			// Anything below the physics contact tolerance is noise: the
			// capsule rests one skin width above the floor, so a few
			// millimetres of vertical error is always there. Chasing it is
			// exactly the constant jitter this code used to produce.
			if (error.magnitude < 0.03f)
			{
				error = Vector3.zero;
			}
			if (_local.FPController != null && (bool)_local.FPController.Grounded && Mathf.Abs(error.y) < 0.15f)
			{
				error.y = 0f;
			}

			bool teleport = error.magnitude > HardSnapDistance;
			if (!teleport && _lastCorrectionPos.x != float.MaxValue && (pos - _lastCorrectionPos).magnitude > 3f)
			{
				teleport = true;
			}
			_lastCorrectionPos = pos;

			if (teleport)
			{
				SnapLocal(pos, yaw, hasPitch, pitch);
				ClearHistory();
				StopCorrection();
				Debug.Log("[Net] correction snap from=(" + Fmt(before) + ") to=(" + Fmt(pos) + ") d=" + error.magnitude.ToString("F2") + " ack=" + ack);
				return;
			}

			if (error.sqrMagnitude < 0.000004f && Mathf.Abs(yawError) < 0.05f && Mathf.Abs(pitchError) < 0.05f)
			{
				return;
			}

			float distance = error.magnitude;
			float duration = distance <= SmoothDistance ? 0.1f : Mathf.Lerp(0.1f, 0.3f, Mathf.InverseLerp(SmoothDistance, HardSnapDistance, distance));

			// Accumulate instead of overwriting: a new snapshot arrives every
			// 100 ms while a correction needs ~120 ms to play out, so
			// replacing the remainder threw away work and never converged.
			_corrOffset += error;
			_corrOffset = Vector3.ClampMagnitude(_corrOffset, HardSnapDistance - 0.01f);
			// Yaw and pitch are simulated from this client's own input, so
			// "correcting" them fights the player's hand. Only position is
			// reconciled here.
			_corrYawDelta = 0f;
			_corrPitchDelta = 0f;
			_corrYawDelta = Mathf.Clamp(_corrYawDelta, -10f, 10f);
			_corrPitchDelta = Mathf.Clamp(_corrPitchDelta, -10f, 10f);
			_corrRemaining = duration;
			_corrActive = true;
			_lastHealth = -1;
			_lastServerPos = pos;
			if (Time.unscaledTime >= _nextPosLog)
			{
				_nextPosLog = Time.unscaledTime + 0.5f;
				Debug.Log("[Net] correction from=(" + Fmt(before) + ") d=" + distance.ToString("F2") + " ack=" + ack + " smooth=" + duration.ToString("F2"));
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] correction: " + e.Message);
		}
	}

	private void SnapLocal(Vector3 pos, float yaw, bool hasPitch, float pitch)
	{
		if (_local == null)
		{
			return;
		}
		_local.FPController.SetPosition(pos);
		if (_local.FPCamera != null)
		{
			float p = hasPitch ? pitch : _local.FPCamera.Pitch;
			_local.FPCamera.SetRotation(new Vector2(Mathf.Clamp(p, -89f, 89f), yaw));
		}
		_lastServerPos = pos;
	}

	private void UpdateLocalCorrection()
	{
		if (!_corrActive)
		{
			return;
		}
		NetClient client = NetClient.Instance;
		if (client == null || !client.IsReady || client.LocalSession || _local == null)
		{
			StopCorrection();
			return;
		}
		float dt = Time.deltaTime;
		if (_corrRemaining <= 0f || dt <= 0f)
		{
			StopCorrection();
			return;
		}
		// Move, never teleport: the CharacterController sorts out walls, steps
		// and slopes itself, and the residual is capped to 3 m/s so even a
		// large error is a glide instead of a pop.
		float k = Mathf.Clamp01(dt / 0.12f);
		float maxStep = 3f * dt;
		Vector3 step = Vector3.ClampMagnitude(_corrOffset * k, maxStep);
		if (step.sqrMagnitude > 0.00000001f)
		{
			CharacterController controller = _local.FPController != null ? _local.FPController.mCharacterController : null;
			if (controller != null && controller.enabled)
			{
				controller.Move(step);
			}
			else
			{
				_local.FPController.SetPosition(_local.transform.position + step);
			}
			_corrOffset -= step;
		}
		_corrRemaining -= dt;
		if (_corrRemaining <= 0f || (_corrOffset.sqrMagnitude < 0.000001f && Mathf.Abs(_corrYawDelta) < 0.01f && Mathf.Abs(_corrPitchDelta) < 0.01f))
		{
			StopCorrection();
		}
	}

	public void OnSnapshot(NetPacketReader reader)
	{
		NetClient client = NetClient.Instance;
		if (client == null)
		{
			return;
		}

		reader.GetUInt();
		reader.GetFloat();
		byte state = reader.GetByte();
		int blue = reader.GetUShort();
		int red = reader.GetUShort();
		float timer = reader.GetFloat();
		int count = reader.GetByte();
		ushort myId = client.PlayerId;
		HashSet<ushort> visiblePlayers = new HashSet<ushort>();
		ApplyScore(state, blue, red, timer);

		for (int i = 0; i < count; i++)
		{
			ushort id = reader.GetUShort();
			if (id != myId)
			{
				visiblePlayers.Add(id);
			}
			byte flags = reader.GetByte();
			byte team = reader.GetByte();
			float x = reader.GetFloat();
			float y = reader.GetFloat();
			float z = reader.GetFloat();
			float yaw = reader.GetFloat();
			float pitch = reader.GetFloat();
			ushort health = reader.GetUShort();
			byte slot = reader.GetByte();
			int weaponId = reader.GetUShort();
			int weaponSkin = reader.GetUShort();
			reader.GetUShort();
			reader.GetUShort();

			bool alive = (flags & 1) != 0;
			bool zombie = (flags & 2) != 0;
			Vector3 pos = new Vector3(x, y, z);
			try
			{
				if (id == myId)
				{
					ApplyLocal(pos, health, alive);
				}
				else
				{
					ApplyRemote(id, flags, team, pos, yaw, pitch, slot, weaponId, weaponSkin, health, zombie, alive);
				}
			}
			catch (Exception e)
			{
				Debug.LogWarning("[Net] player " + id + " update: " + e.Message);
			}
		}

		// The server omits enemies hidden by map geometry. Hide their last
		// rendered position too, otherwise a stale model would remain visible.
		foreach (Remote remote in _remotes.Values)
		{
			if (!visiblePlayers.Contains(remote.Id))
			{
				if (remote.Root != null) remote.Root.SetActive(false);
				remote.ClearSamples();
			}
		}
	}

	private void ApplyLocal(Vector3 pos, ushort health, bool alive)
	{
		if (_local == null || !alive)
		{
			return;
		}
		if (_lastHealth != health)
		{
			_lastHealth = health;
			_local.SetHealth(health);
		}

		Vector3 current = _local.transform.position;
		float d = (current - pos).magnitude;
		bool serverMoved = _lastServerPos.x == float.MaxValue || (pos - _lastServerPos).magnitude >= 0.05f;
		if ((serverMoved || d >= 0.25f) && Time.unscaledTime >= _nextPosLog)
		{
			_nextPosLog = Time.unscaledTime + 0.1f;
			_lastServerPos = pos;
			Debug.Log("[pos] local=(" + Fmt(current) + ") server=(" + Fmt(pos) + ") d=" + d.ToString("F2"));
		}
	}

	private void ApplyRemote(ushort id, byte flags, byte team, Vector3 pos, float yaw, float pitch, byte slot, int weaponId, int weaponSkin, ushort health, bool zombie, bool alive)
	{
		Remote r;
		if (!_remotes.TryGetValue(id, out r))
		{
			r = Spawn(id, pos, yaw);
			if (r == null)
			{
				return;
			}
		}

		r.Health = health;
		if (r.Zombie != zombie)
		{
			r.Zombie = zombie;
			if (r.Skin != null)
			{
				r.Skin.PlayerSkinID = zombie ? 99 : 0;
				r.Skin.UpdateSkin();
			}
			r.WeaponSlot = -1;
			Debug.Log("[Net] remote " + id + " zombie=" + zombie);
		}

		if (r.Alive != alive)
		{
			r.Alive = alive;
			if (alive)
			{
				ShowRemote(r, pos, yaw, pitch);
			}
			else
			{
				HideRemote(r);
			}
			Debug.Log("[Net] remote " + id + " alive=" + alive);
		}
		if (!alive || r.Skin == null)
		{
			return;
		}

		// A previously occluded player may become visible again without an
		// alive-state transition. Reactivate the cached remote model.
		if (r.Root != null && !r.Root.activeSelf) r.Root.SetActive(true);

		if (r.Team != team)
		{
			r.Team = team;
			r.Skin.PlayerTeam = (Team)team;
			r.Skin.UpdateSkin();
		}

		if (r.SampleCount > 0)
		{
			RemoteSample last = r.GetSample(r.SampleCount - 1);
			if ((pos - last.Pos).sqrMagnitude > RemoteTeleportDistance * RemoteTeleportDistance)
			{
				r.ClearSamples();
			}
		}
		RemoteSample sample = default(RemoteSample);
		sample.Time = Time.unscaledTime;
		sample.Pos = pos;
		sample.Yaw = yaw;
		sample.Pitch = pitch;
		sample.Flags = flags;
		r.AddSample(sample);

		r.Skin.SetGrounded((flags & 4) != 0);

		if (r.WeaponSlot != slot || r.WeaponId != weaponId || r.WeaponSkinId != weaponSkin)
		{
			r.WeaponSlot = slot;
			r.WeaponId = weaponId;
			r.WeaponSkinId = weaponSkin;
			ApplyRemoteWeapon(r, slot, weaponId, weaponSkin);
		}
	}

	private void RenderRemotes()
	{
		if (_remotes.Count == 0)
		{
			return;
		}
		float renderTime = Time.unscaledTime - RemoteDelay;
		float frameDelta = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
		foreach (Remote r in _remotes.Values)
		{
			if (!r.Alive || r.Skin == null || r.SampleCount == 0)
			{
				continue;
			}
			Vector3 pos;
			float yaw;
			float pitch;
			Evaluate(r, renderTime, out pos, out yaw, out pitch);

			Vector3 delta = pos - r.Position;
			float speed = delta.magnitude / frameDelta;
			float signed = 0f;
			if (speed > 0.2f)
			{
				Vector3 dir = delta.normalized;
				float yawRad = yaw * Mathf.PI / 180f;
				Vector3 forward = new Vector3(Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
				signed = Vector3.Dot(dir, forward) >= 0f ? speed : -speed;
			}
			r.Position = pos;
			r.Yaw = yaw;
			r.Pitch = pitch;

			r.Skin.SetPosition(pos);
			r.Skin.SetRotation(new Vector3(0f, yaw, 0f));
			r.Skin.SetMove(Mathf.Clamp(signed, -8f, 8f));
			r.Skin.SetRotate(0f - (float)Math.Round(pitch / 60f, 1));
		}
	}

	private static void Evaluate(Remote r, float renderTime, out Vector3 pos, out float yaw, out float pitch)
	{
		int count = r.SampleCount;
		if (count == 1)
		{
			RemoteSample only = r.GetSample(0);
			pos = only.Pos;
			yaw = only.Yaw;
			pitch = only.Pitch;
			return;
		}

		RemoteSample first = r.GetSample(0);
		RemoteSample last = r.GetSample(count - 1);
		if (renderTime <= first.Time)
		{
			pos = first.Pos;
			yaw = first.Yaw;
			pitch = first.Pitch;
			return;
		}
		if (renderTime >= last.Time)
		{
			RemoteSample prev = r.GetSample(count - 2);
			float gap = Mathf.Max(last.Time - prev.Time, 0.0001f);
			float extrapolate = Mathf.Min(renderTime - last.Time, MaxExtrapolation);
			Vector3 velocity = (last.Pos - prev.Pos) / gap;
			Vector3 step = velocity * extrapolate;
			if (step.sqrMagnitude > 4f)
			{
				step = step.normalized * 2f;
			}
			pos = last.Pos + step;
			yaw = last.Yaw;
			pitch = last.Pitch;
			return;
		}

		for (int i = 1; i < count; i++)
		{
			RemoteSample b = r.GetSample(i);
			if (b.Time < renderTime)
			{
				continue;
			}
			RemoteSample a = r.GetSample(i - 1);
			float span = b.Time - a.Time;
			float t = span > 0.0001f ? Mathf.Clamp01((renderTime - a.Time) / span) : 1f;
			pos = Vector3.Lerp(a.Pos, b.Pos, t);
			yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
			pitch = Mathf.Lerp(a.Pitch, b.Pitch, t);
			return;
		}
		pos = last.Pos;
		yaw = last.Yaw;
		pitch = last.Pitch;
	}

	private void ShowRemote(Remote r, Vector3 pos, float yaw, float pitch)
	{
		if (r.Root != null)
		{
			r.Root.SetActive(true);
		}
		if (r.Skin == null)
		{
			return;
		}
		r.Skin.gameObject.SetActive(true);
		r.Skin.Dead = false;
		if (r.Skin.PlayerRagdoll != null)
		{
			r.Skin.PlayerRagdoll.Deactive();
		}
		r.ClearSamples();
		RemoteSample sample = default(RemoteSample);
		sample.Time = Time.unscaledTime;
		sample.Pos = pos;
		sample.Yaw = yaw;
		sample.Pitch = pitch;
		r.AddSample(sample);
		r.Position = pos;
		r.Yaw = yaw;
		r.Pitch = pitch;
		r.Skin.SetPosition(pos);
		r.Skin.SetRotation(new Vector3(0f, yaw, 0f));
	}

	private void HideRemote(Remote r)
	{
		if (r.Root != null)
		{
			r.Root.SetActive(false);
		}
		r.ClearSamples();
	}

	private void ApplyRemoteWeapon(Remote r, byte slot, int weaponId, int skinId)
	{
		if (r == null || r.Skin == null)
		{
			return;
		}
		try
		{
			WeaponType weapon = null;
			if (weaponId > 0)
			{
				weapon = WeaponManager.GetWeapon(weaponId);
			}
			if (weapon == null)
			{
				if (slot == 0)
				{
					weapon = WeaponManager.GetKnifeType();
				}
				else if (slot == 1)
				{
					weapon = WeaponManager.GetPistolType();
				}
				else
				{
					weapon = WeaponManager.GetRifleType();
				}
			}
			if (weapon != null && !string.IsNullOrEmpty(weapon.WeaponName))
			{
				r.Skin.SetWeapon(weapon, skinId, -1);
			}
		}
		catch (Exception e)
		{
			if (_weaponLogged.Add(r.Id))
			{
				Debug.LogWarning("[Net] remote " + r.Id + " weapon id=" + weaponId + " skin=" + skinId + " slot=" + slot + ": " + e.Message);
			}
		}
	}

	public void OnWeapon(ushort id, byte slot, int weaponId, int skinId)
	{
		Remote r;
		if (_remotes.TryGetValue(id, out r))
		{
			r.WeaponSlot = slot;
			r.WeaponId = weaponId;
			r.WeaponSkinId = skinId;
			ApplyRemoteWeapon(r, slot, weaponId, skinId);
		}
	}

	/// <summary>Server-authoritative ammo for the local player.</summary>
	public void OnWeaponState(byte slot, int mag, int reserve, int magMax, bool reloading, int reloadEndMs, int weaponId)
	{
		NetClient client = NetClient.Instance;
		if (client == null || !client.IsReady || client.LocalSession)
		{
			return;
		}
		int localSlot = -1;
		if (_local != null && _local.PlayerWeapon != null)
		{
			localSlot = (int)_local.PlayerWeapon.SelectedWeapon - 1;
		}
		if (localSlot != slot)
		{
			return;
		}
		try
		{
			if (UIGameManager.instance != null)
			{
				if (magMax <= 0)
				{
					UIGameManager.SetAmmoLabel(0, -1);
				}
				else
				{
					UIGameManager.SetAmmoLabel(mag, magMax);
				}
			}
			if (_local != null && _local.PlayerWeapon != null && !reloading && !_local.PlayerWeapon.isReload)
			{
				PlayerWeapons.WeaponData data = _local.PlayerWeapon.GetWeaponData((WeaponTypeList)(slot + 1));
				if (data != null && data.Enabled && magMax > 0)
				{
					data.Ammo = mag;
				}
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] weapon state: " + e.Message);
		}
	}

	public void OnShot(ushort id, byte slot, Vector3 origin, Vector3 dir, Vector3 hit, int weaponId = 0, int skinId = 0)
	{
		Remote r;
		if (_remotes.TryGetValue(id, out r) && r.Skin != null && r.Alive)
		{
			try
			{
				if (weaponId > 0 || slot != r.WeaponSlot)
				{
					r.WeaponSlot = slot;
					r.WeaponId = weaponId;
					r.WeaponSkinId = skinId;
					ApplyRemoteWeapon(r, slot, weaponId, skinId);
				}
				r.Skin.Fire();
			}
			catch (Exception e)
			{
				Debug.LogWarning("[Net] remote shot: " + e.Message);
			}
		}
		if (dir.sqrMagnitude > 0.001f)
		{
			DrawTracer(origin, hit);
		}
	}

	private void DrawTracer(Vector3 origin, Vector3 end)
	{
		if ((end - origin).sqrMagnitude < 0.0025f)
		{
			return;
		}
		LineRenderer line = GetTracerLine();
		if (line == null)
		{
			return;
		}
		line.gameObject.SetActive(true);
		line.SetPosition(0, origin);
		line.SetPosition(1, end);
		float now = Time.unscaledTime;
		for (int i = 0; i < _tracers.Count; i++)
		{
			if (_tracers[i].Line == line)
			{
				_tracers[i].EndTime = now + 0.08f;
				return;
			}
		}
	}

	private LineRenderer GetTracerLine()
	{
		float now = Time.unscaledTime;
		for (int i = 0; i < _tracers.Count; i++)
		{
			if (!_tracers[i].Root.activeSelf || now >= _tracers[i].EndTime)
			{
				_tracers[i].Root.SetActive(true);
				return _tracers[i].Line;
			}
		}
		if (_tracers.Count >= MaxTracers)
		{
			return _tracers[0].Line;
		}
		Material material = GetTracerMaterial();
		if (material == null)
		{
			return null;
		}
		GameObject go = new GameObject("NetTracer");
		go.transform.SetParent(base.transform, false);
		LineRenderer line = go.AddComponent<LineRenderer>();
		line.useWorldSpace = true;
		line.positionCount = 2;
		line.startWidth = 0.03f;
		line.endWidth = 0.01f;
		line.numCapVertices = 0;
		line.material = material;
		line.shadowCastingMode = ShadowCastingMode.Off;
		line.receiveShadows = false;
		line.startColor = new Color(1f, 0.9f, 0.5f, 0.9f);
		line.endColor = new Color(1f, 0.55f, 0.15f, 0f);
		Tracer tracer = new Tracer();
		tracer.Root = go;
		tracer.Line = line;
		tracer.EndTime = now + 0.08f;
		_tracers.Add(tracer);
		return line;
	}

	private Material GetTracerMaterial()
	{
		if (_tracerMaterial != null || _tracerMaterialTried)
		{
			return _tracerMaterial;
		}
		_tracerMaterialTried = true;
		Shader shader = Resources.Load<Shader>("shaders/Unlit - Transparent Colored");
		if (shader == null)
		{
			shader = Shader.Find("Unlit/Transparent Colored");
		}
		if (shader == null)
		{
			shader = Shader.Find("Sprites/Default");
		}
		if (shader == null)
		{
			Debug.LogWarning("[Net] tracer shader not found");
			return null;
		}
		_tracerMaterial = new Material(shader);
		_tracerMaterial.mainTexture = Texture2D.whiteTexture;
		return _tracerMaterial;
	}

	private void UpdateTracers()
	{
		if (_tracers.Count == 0)
		{
			return;
		}
		float now = Time.unscaledTime;
		for (int i = 0; i < _tracers.Count; i++)
		{
			if (_tracers[i].Root != null && _tracers[i].Root.activeSelf && now >= _tracers[i].EndTime)
			{
				_tracers[i].Root.SetActive(false);
			}
		}
	}

	public void OnDeath(ushort id)
	{
		Remote r;
		if (!_remotes.TryGetValue(id, out r))
		{
			return;
		}
		r.Alive = false;
		HideRemote(r);
		Debug.Log("[Net] remote " + id + " died");
	}

	public void OnRespawn(ushort id, byte team, bool zombie, ushort health, ushort maxHealth, byte slot, Vector3 pos, float yaw)
	{
		Remote r;
		if (!_remotes.TryGetValue(id, out r))
		{
			r = Spawn(id, pos, yaw);
			if (r == null)
			{
				return;
			}
		}
		r.Alive = true;
		r.Team = team;
		r.Zombie = zombie;
		r.Health = health;
		r.MaxHealth = maxHealth;
		r.WeaponSlot = -1;
		r.WeaponId = -1;
		ShowRemote(r, pos, yaw, 0f);
		if (r.Skin != null)
		{
			r.Skin.PlayerTeam = (Team)team;
			r.Skin.PlayerSkinID = zombie ? 99 : 0;
			r.Skin.UpdateSkin();
			r.Skin.SetMove(0f);
		}
		Debug.Log("[Net] remote " + id + " respawn team=" + team + " zombie=" + zombie + " hp=" + health + " pos=(" + Fmt(pos) + ")");
	}

	public void SyncPlayers(List<NetClient.PlayerInfo> players)
	{
		if (players == null)
		{
			return;
		}
		if (Application.loadedLevelName == "Menu" || Application.loadedLevelName == "MainTutorial" || Application.loadedLevelName == "Shooting Range")
		{
			return;
		}
		HashSet<ushort> seen = new HashSet<ushort>();
		NetClient client = NetClient.Instance;
		for (int i = 0; i < players.Count; i++)
		{
			NetClient.PlayerInfo info = players[i];
			if (client != null && info.Id == client.PlayerId)
			{
				continue;
			}
			seen.Add(info.Id);
			Remote r;
			if (!_remotes.TryGetValue(info.Id, out r))
			{
				Vector3 pos = client != null ? client.Spawn : Vector3.zero;
				r = Spawn(info.Id, pos, 0f);
				if (r == null)
				{
					continue;
				}
				r.Alive = false;
				if (r.Root != null)
				{
					r.Root.SetActive(false);
				}
				VlalLog.Info("sync remote id=" + info.Id + " name=" + info.Name + " team=" + info.Team);
			}
			if (r.Team != info.Team)
			{
				r.Team = info.Team;
				if (r.Skin != null)
				{
					r.Skin.PlayerTeam = (Team)info.Team;
					r.Skin.UpdateSkin();
				}
			}
		}

		List<ushort> remove = null;
		foreach (ushort id in _remotes.Keys)
		{
			if (!seen.Contains(id))
			{
				if (remove == null)
				{
					remove = new List<ushort>();
				}
				remove.Add(id);
			}
		}
		if (remove != null)
		{
			for (int i = 0; i < remove.Count; i++)
			{
				Remote r = _remotes[remove[i]];
				if (r.Root != null)
				{
					UnityEngine.Object.Destroy(r.Root);
				}
				_remotes.Remove(remove[i]);
				Debug.Log("[Net] remote " + remove[i] + " left");
			}
		}
	}

	private Remote Spawn(ushort id, Vector3 pos, float yaw)
	{
		if (_prefab == null)
		{
			_prefab = Resources.Load<GameObject>("player/ControllerManager");
			if (_prefab == null)
			{
				_prefab = Resources.Load<GameObject>("Player/ControllerManager");
			}
		}
		if (_prefab == null)
		{
			Debug.LogWarning("[Net] remote prefab not found (player/ControllerManager)");
			return null;
		}

		GameObject root;
		ControllerManager.ForceRemote = true;
		try
		{
			root = UnityEngine.Object.Instantiate(_prefab, Vector3.zero, Quaternion.identity);
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] remote spawn: " + e.Message);
			ControllerManager.ForceRemote = false;
			return null;
		}
		ControllerManager.ForceRemote = false;

		root.name = "Remote " + id;
		root.transform.position = pos;
		root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
		ControllerManager controller = root.GetComponent<ControllerManager>();
		PlayerSkin skin = controller != null ? controller.PlayerSkin : null;
		if (skin == null)
		{
			skin = root.GetComponentInChildren<PlayerSkin>(true);
		}
		if (skin == null && GameSettings.instance != null && GameSettings.instance.PlayerSkin != null)
		{
			GameObject skinObject = UnityEngine.Object.Instantiate(GameSettings.instance.PlayerSkin, root.transform);
			skinObject.transform.localPosition = Vector3.zero;
			skin = skinObject.GetComponent<PlayerSkin>();
			if (controller != null)
			{
				controller.PlayerSkin = skin;
			}
		}
		if (skin == null)
		{
			Debug.LogWarning("[Net] remote skin missing");
			VlalLog.Info("remote skin missing id=" + id);
			UnityEngine.Object.Destroy(root);
			return null;
		}
		skin.PlayerTeam = (Team)1;
		skin.PlayerSkinID = 0;
		try
		{
			skin.UpdateSkin();
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] remote skin update: " + e.Message);
			VlalLog.Info("remote skin update error id=" + id + ": " + e.Message);
		}
		skin.SetPosition(pos);
		skin.SetRotation(new Vector3(0f, yaw, 0f));

		skin.gameObject.SetActive(true);
		skin.Dead = false;
		if (skin.PlayerRagdoll != null)
		{
			skin.PlayerRagdoll.Deactive();
		}
		root.SetActive(true);

		Remote remote = new Remote();
		remote.Id = id;
		remote.Root = root;
		remote.Skin = skin;
		remote.Position = pos;
		remote.Yaw = yaw;
		RemoteSample sample = default(RemoteSample);
		sample.Time = Time.unscaledTime;
		sample.Pos = pos;
		sample.Yaw = yaw;
		remote.AddSample(sample);
		_remotes[id] = remote;
		Debug.Log("[Net] remote " + id + " spawned at (" + Fmt(pos) + ")");
		VlalLog.Info("remote spawn id=" + id + " pos=(" + Fmt(pos) + ") skin=" + (skin != null) + " renderer=" + (skin.PlayerRenderer != null) + " enabled=" + (skin.PlayerRenderer != null && skin.PlayerRenderer.enabled) + " active=" + skin.gameObject.activeInHierarchy + " atlas=" + (skin.PlayerAtlas != null));
		return remote;
	}

	private void ApplyScore(byte state, int blue, int red, float timer)
	{
		if (Time.unscaledTime < _nextScoreAt)
		{
			return;
		}
		_nextScoreAt = Time.unscaledTime + 0.25f;
		if (UIGameManager.instance == null)
		{
			return;
		}
		try
		{
			int max = 100;
			NetClient client = NetClient.Instance;
			if (client != null && client.RoomMode == (byte)GameMode.ZombieSurvival)
			{
				max = 20;
			}
			if (blue != _lastBlue || red != _lastRed)
			{
				if (_lastBlue < 0)
				{
					UIGameManager.SetActiveScore(true, max);
				}
				UIGameManager.UpdateScoreLabel(max, blue, red);
				_lastBlue = blue;
				_lastRed = red;
			}
			int seconds = Mathf.Max(0, Mathf.CeilToInt(timer));
			if (seconds != _lastTimerSec)
			{
				_lastTimerSec = seconds;
				UIGameManager.StartScoreTimer(timer, null);
			}
			if (state != _lastRoundState)
			{
				_lastRoundState = state;
				GameManager.NetSetRoundState((RoundState)state);
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("[Net] score: " + e.Message);
		}
	}

	private static string Fmt(Vector3 v)
	{
		return v.x.ToString("F2") + "," + v.y.ToString("F2") + "," + v.z.ToString("F2");
	}
}
