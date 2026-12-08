using System;
using System.Collections;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using UnityEngine;

public class mPhotonSettings : MonoBehaviour
{
	public int SelectRegion = -1;

	public string[] Regions;

	public static bool ConnectChat;

	private string SelectMap;

	private static mPhotonSettings instance;

	private bool newRegion;

	private bool wantServerPanel;

	private bool namePromptOpen;

	private bool namePromptPending;

	private bool nameFiltering;

	private void Awake()
	{
		if (DeviceIntegrityGuard.IsBlocked)
		{
			return;
		}
		instance = this;
		PhotonNetwork.AddSendMonoMessageTargets(base.gameObject);
		NetClient client = NetClient.Ensure();
		client.Ready += OnNetReady;
		client.Disconnected += OnNetDisconnected;
		client.Joined += OnNetJoined;
		client.Denied += OnNetDenied;
		client.NameRequired += ShowNamePrompt;
		client.NameAccepted += OnNameAccepted;
		client.NameDenied += OnNameDenied;
	}

	private void OnDestroy()
	{
		if (NetClient.Instance != null)
		{
			NetClient.Instance.Ready -= OnNetReady;
			NetClient.Instance.Disconnected -= OnNetDisconnected;
			NetClient.Instance.Joined -= OnNetJoined;
			NetClient.Instance.Denied -= OnNetDenied;
			NetClient.Instance.NameRequired -= ShowNamePrompt;
			NetClient.Instance.NameAccepted -= OnNameAccepted;
			NetClient.Instance.NameDenied -= OnNameDenied;
		}
		if (instance == this)
		{
			instance = null;
		}
	}

	private void Start()
	{
		if (DeviceIntegrityGuard.IsBlocked)
		{
			return;
		}
		instance = this;
		PhotonNetwork.automaticallySyncScene = true;
		PhotonNetwork.offlineMode = false;
		NetClient.Ensure().AutoConnect();
	}

	public void OnConnectToPhoton(int sr)
	{
		SelectRegion = sr;
		OpenServerPanel();
	}

	public void OnConnectToPhotonBestRegion()
	{
		OpenServerPanel();
	}

	private void OpenServerPanel()
	{
		if (!AccountManager.isConnect)
		{
			UIToast.Show(Localization.Get("Connection account"));
			return;
		}

		NetClient client = NetClient.Ensure();
		if (client.IsReady)
		{
			mPopUp.HideAll("Server");
			mPanelManager.ShowPanel("Server", true);
			client.RequestRooms();
			return;
		}

		wantServerPanel = true;
		mPopUp.ShowText(Localization.Get("Connecting") + "...");
		client.ConnectNow();
	}

	public void OnSelectBestRegion(string region)
	{
		if (!(PlayerPrefs.GetString("SelectRegion") == region))
		{
			PlayerPrefs.SetString("SelectRegion", region);
			newRegion = true;
			mVersionManager.UpdateRegion();
		}
	}

	private void OnNetReady()
	{
		Debug.Log("[Net] ready, account=" + NetClient.Instance.AccountId + " name=\"" + NetClient.Instance.AccountName + "\"");
		VlalLog.Info("ready account=" + NetClient.Instance.AccountId + " name=\"" + NetClient.Instance.AccountName + "\"");
		VlalLog.Info("ready:begin");
		if (!string.IsNullOrEmpty(NetClient.Instance.AccountName))
		{
			VlalLog.Info("ready:apply-call");
			ApplyAccountName(NetClient.Instance.AccountName);
			VlalLog.Info("ready:apply-done");
		}
		if (wantServerPanel)
		{
			VlalLog.Info("ready:panel");
			wantServerPanel = false;
			mPopUp.HideAll("Server");
			mPanelManager.ShowPanel("Server", true);
			NetClient.Instance.RequestRooms();
		}
		VlalLog.Info("ready:end");
	}

	private void OnNetDisconnected()
	{
		wantServerPanel = false;
		mPopUp.HideAll("Menu");
		UIToast.Show("Соединение с сервером потеряно");
	}

	private void OnNetDenied(string reason)
	{
		wantServerPanel = false;
		mPopUp.HideAll("Server");
		UIToast.Show(Localization.Get("Error") + ": " + reason);
	}

	private void OnNetJoined()
	{
		NetClient client = NetClient.Instance;
		client.EndLocalSession();
		SelectMap = client.RoomMap;
		Debug.Log("[Net] loading map " + SelectMap + " room=" + client.RoomId);
		mPopUp.ShowText(Localization.Get("Loading") + "...");
		PhotonNetwork.offlineMode = true;
		PhotonNetwork.CreateRoom(SelectMap);
		Room room = PhotonNetwork.room;
		if (room != null)
		{
			room.maxPlayers = Mathf.Clamp(client.RoomMaxPlayers, 2, 255);
			ExitGames.Client.Photon.Hashtable props = new ExitGames.Client.Photon.Hashtable();
			props["mode"] = (int)client.RoomMode;
			props["roundstate"] = (int)client.RoomState;
			props["curScn"] = SelectMap;
			props["maxplayers"] = client.RoomMaxPlayers;
			room.SetCustomProperties(props);
			Debug.Log("[Net] fake room mode=" + client.RoomMode + " state=" + client.RoomState + " max=" + client.RoomMaxPlayers);
		}
	}

	private void ShowNamePrompt()
	{
		if (namePromptOpen || namePromptPending)
		{
			return;
		}
		namePromptPending = true;
		VlalLog.Info("prompt:queue loading=" + Application.isLoadingLevel);
		try
		{
			StartCoroutine(ShowNamePromptRoutine());
		}
		catch (Exception e)
		{
			namePromptPending = false;
			VlalLog.Info("prompt:start-error " + e);
		}
	}

	private IEnumerator ShowNamePromptRoutine()
	{
		while (Application.isLoadingLevel)
		{
			yield return null;
		}
		yield return null;
		yield return null;
		float until = Time.unscaledTime + 1.5f;
		while (Time.unscaledTime < until)
		{
			yield return null;
		}
		float popupUntil = Time.unscaledTime + 5f;
		while (!mPopUp.IsReady && Time.unscaledTime < popupUntil)
		{
			yield return null;
		}
		namePromptPending = false;
		if (namePromptOpen)
		{
			yield break;
		}
		if (NetClient.Instance == null || !string.IsNullOrEmpty(NetClient.Instance.AccountName))
		{
			VlalLog.Info("prompt:skip");
			yield break;
		}
		if (!mPopUp.IsReady)
		{
			VlalLog.Info("prompt:no-popup");
			yield break;
		}
		VlalLog.Info("prompt:open");
		try
		{
			mPopUp.ShowInput(string.Empty, "Ваш ник", NetProtocol.NameMax, UIInput.KeyboardType.Default, OnNameSubmit, OnNameChange, Localization.Get("Back"), null, "Ok", OnNameSave);
			namePromptOpen = true;
			VlalLog.Info("prompt:shown");
		}
		catch (Exception e)
		{
			VlalLog.Info("prompt:error " + e);
		}
	}

	private void OnNameSubmit()
	{
		if (nameFiltering)
		{
			return;
		}
		nameFiltering = true;
		try
		{
			string filtered = NetProtocol.FilterName(mPopUp.GetInputText());
			if (filtered != mPopUp.GetInputText())
			{
				mPopUp.SetInputText(filtered);
			}
		}
		finally
		{
			nameFiltering = false;
		}
	}

	private void OnNameChange()
	{
		if (nameFiltering)
		{
			return;
		}
		nameFiltering = true;
		try
		{
			string filtered = NetProtocol.FilterName(mPopUp.GetInputText());
			if (filtered != mPopUp.GetInputText())
			{
				mPopUp.SetInputText(filtered);
			}
		}
		finally
		{
			nameFiltering = false;
		}
	}

	private void OnApplicationPause(bool pause)
	{
		VlalLog.Info("app:pause " + pause);
	}

	private void OnApplicationFocus(bool focus)
	{
		VlalLog.Info("app:focus " + focus);
	}

	private void OnApplicationQuit()
	{
		VlalLog.Info("app:quit");
	}

	private void OnNameSave()
	{
		string name = NetProtocol.FilterName(mPopUp.GetInputText());
		string error = NetProtocol.ValidateName(name);
		VlalLog.Info("name:save \"" + name + "\" error=" + (error ?? "none"));
		if (error != null)
		{
			UIToast.Show(error);
			return;
		}
		NetClient.Instance.SetName(name);
		mPopUp.ShowText(Localization.Get("Please wait") + "...");
	}

	private void OnNameAccepted(string name)
	{
		VlalLog.Info("name:ok \"" + name + "\"");
		namePromptOpen = false;
		ApplyAccountName(name);
		mPopUp.HideAll("Menu");
		UIToast.Show("Добро пожаловать, " + name);
		NetClient.Instance.RequestRooms();
	}

	private void OnNameDenied(string reason)
	{
		VlalLog.Info("name:deny \"" + reason + "\"");
		namePromptOpen = false;
		UIToast.Show("Ник: " + reason);
		ShowNamePrompt();
	}

	private static void ApplyAccountName(string name)
	{
		VlalLog.Info("name:apply connect=" + (bool)AccountManager.isConnect);
		if (!AccountManager.isConnect)
		{
			return;
		}
		AccountManager.AccountName = name;
		VlalLog.Info("name:apply-set");
		AccountManager.SaveLocal();
		VlalLog.Info("name:apply-saved");
		EventManager.Dispatch("AccountUpdate");
		VlalLog.Info("name:apply-done");
	}

	private void OnConnectedToPhoton()
	{
		mVersionManager.UpdateRegion();
		PhotonNetwork.playerName = AccountManager.AccountName;
		PhotonNetwork.player.SetLevel(AccountManager.GetLevel());
		mPopUp.HideAll("Server");
	}

	private void OnDisconnectedFromPhoton()
	{
		SelectRegion = -1;
		mPopUp.HideAll("Menu");
	}

	private void OnLeftRoom()
	{
		SelectRegion = -1;
	}

	private void OnFailedToConnectToPhoton(DisconnectCause cause)
	{
		UIToast.Show("Failed: " + cause);
	}

	private void OnConnectionFail(DisconnectCause cause)
	{
		UIToast.Show("Fail: " + cause);
	}

	public static void OnCreateServer()
	{
		ConnectChat = false;
		if (NetClient.Instance != null)
		{
			NetClient.Instance.EndLocalSession();
		}
		if (!AccountManager.isConnect)
		{
			UIToast.Show(Localization.Get("Connection account"));
			return;
		}
		if (NetClient.Instance == null || !NetClient.Instance.IsReady)
		{
			UIToast.Show(Localization.Get("Connecting") + "...");
			return;
		}
		if (string.IsNullOrEmpty(NetClient.Instance.AccountName))
		{
			UIToast.Show("Сначала выберите ник");
			return;
		}

		GameMode gameMode = mCreateServer.GetGameMode();
		if (gameMode != GameMode.TeamDeathmatch && gameMode != GameMode.ZombieSurvival)
		{
			UIToast.Show("Этот режим пока недоступен");
			return;
		}

		mPopUp.ShowText(Localization.Get("Creating Server") + "...");
		string serverName = mCreateServer.GetServerName();
		int maxPlayers = Mathf.Clamp(mCreateServer.GetMaxPlayers(), 4, 12);
		string password = mCreateServer.GetPassword();
		instance.SelectMap = mCreateServer.GetMap();

		NetClient.Instance.CreateRoom(serverName, password, (byte)gameMode, instance.SelectMap, (byte)maxPlayers);
	}

	public static void OnJoinChat(string chatName)
	{
		ConnectChat = true;
		mPopUp.ShowText(Localization.Get("Please wait") + "...");
	}

	public static void OnQuickPlay(string mode, string map, int maxPlayers)
	{
		ConnectChat = false;
		RoomInfo[] roomList = NetClient.Instance != null ? NetClient.Instance.Rooms : new RoomInfo[0];
		List<RoomInfo> list = new List<RoomInfo>();
		for (int i = 0; i < roomList.Length; i++)
		{
			if (roomList[i].playerCount >= roomList[i].maxPlayers)
			{
				continue;
			}
			if (roomList[i].GetPassword() != string.Empty)
			{
				continue;
			}
			if (mode != "Any" && roomList[i].GetGameMode().ToString() != mode)
			{
				continue;
			}
			if (map != Localization.Get("Any") && roomList[i].GetSceneName() != map)
			{
				continue;
			}
			if (maxPlayers != 0 && roomList[i].maxPlayers != maxPlayers)
			{
				continue;
			}
			list.Add(roomList[i]);
		}
		if (list.Count != 0)
		{
			RoomInfo room = list[UnityEngine.Random.Range(0, list.Count)];
			OnJoinServer(room);
			return;
		}
		mPopUp.HideAll("Server");
		mPopUp.ShowPopup(Localization.Get("The server with the selected data was not found. You want to create your own server?"), Localization.Get("Search Server"), Localization.Get("No"), () =>
		{
			mPopUp.HideAll("Server");
		}, Localization.Get("Yes"), () =>
		{
			mCreateServer.OpenPanel();
			mPopUp.HideAll("CreateServer");
		});
	}

	public void OnCreateServerOffline(string scene)
	{
		StartCoroutine(CreateOfflineRoom(scene));
	}

	private System.Collections.IEnumerator CreateOfflineRoom(string scene)
	{
		if (!AccountManager.isConnect)
		{
			UIToast.Show(Localization.Get("Connection account"));
			yield break;
		}
		NetClient.Ensure().BeginLocalSession();
		Debug.Log("[Offline] start scene=" + scene + " connected=" + PhotonNetwork.connected + " offline=" + PhotonNetwork.offlineMode + " room=" + ((PhotonNetwork.room == null) ? "null" : PhotonNetwork.room.name));
		if (PhotonNetwork.connected || PhotonNetwork.offlineMode)
		{
			PhotonNetwork.Disconnect();
			yield return new WaitForSeconds(0.5f);
		}
		if (PhotonNetwork.offlineMode)
		{
			PhotonNetwork.offlineMode = false;
			yield return null;
		}
		PhotonNetwork.offlineMode = true;
		SelectMap = scene;
		bool flag = PhotonNetwork.CreateRoom(scene);
		Debug.Log("[Offline] create scene=" + scene + " ok=" + flag + " offline=" + PhotonNetwork.offlineMode + " room=" + ((PhotonNetwork.room == null) ? "null" : PhotonNetwork.room.name));
	}

	public static void OnJoinServer(RoomInfo room)
	{
		OnJoinServer(room, string.Empty);
	}

	public static void OnJoinServer(RoomInfo room, string password)
	{
		ConnectChat = false;
		if (NetClient.Instance != null)
		{
			NetClient.Instance.EndLocalSession();
		}
		if (!AccountManager.isConnect)
		{
			UIToast.Show(Localization.Get("Connection account"));
			return;
		}
		if (NetClient.Instance == null || !NetClient.Instance.IsReady)
		{
			UIToast.Show(Localization.Get("Connecting") + "...");
			return;
		}
		if (string.IsNullOrEmpty(NetClient.Instance.AccountName))
		{
			UIToast.Show("Сначала выберите ник");
			return;
		}

		object idValue;
		if (!room.customProperties.TryGetValue("roomId", out idValue))
		{
			UIToast.Show(Localization.Get("Error"));
			return;
		}

		mPopUp.ShowText(Localization.Get("Connecting") + "...");
		instance.SelectMap = room.GetSceneName();
		NetClient.Instance.JoinRoom((int)idValue, password);
	}

	private void OnJoinedRoom()
	{
		if (PhotonNetwork.offlineMode)
		{
			mPopUp.ShowText(Localization.Get("Loading") + "...");
			LevelManager.LoadLevel(SelectMap);
			if (NetClient.Instance != null && !NetClient.Instance.LocalSession && NetClient.Instance.RoomId >= 0)
			{
				NetClient.Instance.SpawnLocalPlayer();
			}
		}
		else if (ConnectChat)
		{
			mPopUp.HideAll("ChatWindow", false);
		}
		else
		{
			mPopUp.ShowText(Localization.Get("Loading") + "...");
			PhotonNetwork.isMessageQueueRunning = false;
			PhotonNetwork.LoadLevel(SelectMap);
		}
	}

	private void OnPhotonJoinRoomFailed()
	{
		mPopUp.HideAll("ServerList", false);
		UIToast.Show(Localization.Get("The server is full"));
	}
}
