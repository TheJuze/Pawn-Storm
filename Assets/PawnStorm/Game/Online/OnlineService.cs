using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PawnStorm.Core;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>The game the host sends to its guest: on joining and again on every reconnect.</summary>
    [Serializable]
    public sealed class OnlineSetup
    {
        public RuleSet rules;
        public int initialSeconds, incrementSeconds;
        public int hostSide;
        public string whiteName, blackName;
        /// <summary>Length of the host's log when this was sent: the guest replays that much without UI.</summary>
        public int logLength;

        public TimeControl TimeControl => new TimeControl(initialSeconds, incrementSeconds);
        public Side HostSide => (Side)hostSide;
        public OnlineSetup Clone() => (OnlineSetup)MemberwiseClone();
    }

    [Serializable]
    sealed class OnlineHello
    {
        public string playerId;
        public string name;
        public string version;
    }

    /// <summary>
    /// Online games through Unity Multiplayer Services: a private two-player session found by its join code, connected
    /// through Unity's relay over secure WebSockets (the only transport a browser has, used on every platform so a desktop
    /// and a browser can meet). Messages are NGO named messages; no networked GameObjects are needed for a turn-based game.
    /// One instance for the whole app: it outlives the screens (lobby → game → a fresh game screen after a reconnect).
    /// Every way of handing a code to the guest (typed, copied, shared, later a friend's invite) ends in <see cref="JoinAsync"/>.
    /// </summary>
    public sealed class OnlineService : IOnlineLink
    {
        const string MessageName = "pawnstorm";
        const int MaxMessageBytes = 256 * 1024;
        const float ReconnectEverySeconds = 4f;

        public static OnlineService Instance { get; } = new OnlineService();

        ISession _session;
        NetworkManager _net;
        OnlineSetup _setup;
        string _guestPlayerId;
        ulong _guestClient = ulong.MaxValue;
        bool _connected, _reconnecting;
        Action<NetEvent> _received;
        readonly List<NetEvent> _early = new List<NetEvent>();
        /// <summary>Bumped on leave: async work of an older session must not touch the new one.</summary>
        int _generation;

        public bool IsHost { get; private set; }
        public bool InSession => _session != null;
        public string Code => _session?.Code;

        /// <summary>Host: a guest came for the first time. Start the game screen (synchronously) and return the setup to send.</summary>
        public Func<string, OnlineSetup> GuestArrived;

        /// <summary>Host: the running game; a (re)joining guest gets its whole log.</summary>
        public OnlineSession Game { get; set; }

        /// <summary>Guest: the host sent the game (first time or after a reconnect). Start a fresh game screen synchronously.</summary>
        public event Action<OnlineSetup> SetupReceived;

        /// <summary>Something the player should read: the localized key of a failure (rejected, connection lost for good).</summary>
        public event Action<string> Failed;

        // ---- IOnlineLink ----

        public bool PeerConnected => _connected;

        /// <summary>Events that arrive before a game listens (the guest's log right after the setup) are kept for it.</summary>
        public event Action<NetEvent> Received
        {
            add
            {
                _received += value;
                if (_early.Count == 0) return;
                var early = _early.ToArray();
                _early.Clear();
                foreach (NetEvent e in early) _received?.Invoke(e);
            }
            remove => _received -= value;
        }

        public void Send(NetEvent e) => SendRaw(IsHost ? _guestClient : NetworkManager.ServerClientId, 'e', JsonUtility.ToJson(e));

        // ---- sessions ----

        static async Task SignInAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized) await UnityServices.InitializeAsync();
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        /// <summary>This player's Unity id (stable on this device / browser profile); the key for friends later on.</summary>
        public static string PlayerId => AuthenticationService.Instance.IsSignedIn ? AuthenticationService.Instance.PlayerId : null;

        static NetworkOptions SecureWebSockets => new NetworkOptions { RelayProtocol = RelayProtocol.WSS };

        /// <summary>Opens a private session and returns its join code. The game starts when a guest says hello.</summary>
        public async Task<string> HostAsync()
        {
            await LeaveAsync();
            int generation = _generation;
            await SignInAsync();
            EnsureNetworkManager();
            var options = new SessionOptions { MaxPlayers = 2, IsPrivate = true }
                .WithRelayNetwork()
                .WithNetworkOptions(SecureWebSockets);
            IHostSession session = await MultiplayerService.Instance.CreateSessionAsync(options);
            if (generation != _generation)
            {
                await session.DeleteAsync(); // cancelled while it was being created
                return null;
            }
            IsHost = true;
            _session = session;
            Attach();
            return session.Code;
        }

        /// <summary>Joins by code (or comes back to a session this player is still a member of) and says hello.</summary>
        public async Task JoinAsync(string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            await LeaveAsync();
            int generation = _generation;
            await SignInAsync();
            EnsureNetworkManager();
            ISession session = await JoinOrFindAsync(code);
            if (generation != _generation)
            {
                await session.LeaveAsync();
                return;
            }
            IsHost = false;
            _session = session;
            _connected = true;
            Attach();
            SendHello();
        }

        static async Task<ISession> JoinOrFindAsync(string code)
        {
            try
            {
                return await MultiplayerService.Instance.JoinSessionByCodeAsync(code, new JoinSessionOptions().WithNetworkOptions(SecureWebSockets));
            }
            catch (SessionException)
            {
                // Still a member after a page reload: reconnect instead of joining twice.
                ISession session = await FindJoinedAsync(code);
                if (session == null) throw;
                return session;
            }
        }

        static async Task<ISession> FindJoinedAsync(string code)
        {
            foreach (string id in await MultiplayerService.Instance.GetJoinedSessionIdsAsync())
            {
                try
                {
                    ISession s = await MultiplayerService.Instance.ReconnectToSessionAsync(id);
                    if (s.Code == code) return s;
                    await s.LeaveAsync();
                }
                catch (Exception e) { Debug.LogWarning(e); }
            }
            return null;
        }

        /// <summary>Leaves the session (the host closes it). Safe to call when not in one.</summary>
        public async Task LeaveAsync()
        {
            _generation++;
            ISession session = _session;
            bool host = IsHost;
            _session = null;
            _setup = null;
            _guestPlayerId = null;
            _guestClient = ulong.MaxValue;
            _connected = false;
            _early.Clear();
            Game = null;
            Detach();
            if (session == null) return;
            try
            {
                if (host) await session.AsHost().DeleteAsync();
                else await session.LeaveAsync();
            }
            catch (Exception e) { Debug.LogWarning(e); }
        }

        void EnsureNetworkManager()
        {
            if (_net != null) return;
            // Made in code rather than in the scene: nothing else in the game is networked.
            var go = new GameObject("Online network");
            go.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(go);
            var transport = go.AddComponent<UnityTransport>();
            transport.UseWebSockets = true;
            _net = go.AddComponent<NetworkManager>();
            _net.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false };
            go.SetActive(true);
            _net.OnClientConnectedCallback += OnClientConnected;
            _net.OnClientDisconnectCallback += OnClientDisconnected;
        }

        /// <summary>The session whose events this service listens to.</summary>
        ISession _watched;

        void Attach()
        {
            Detach();
            CustomMessagingManager messages = _net.CustomMessagingManager;
            messages.UnregisterNamedMessageHandler(MessageName);
            messages.RegisterNamedMessageHandler(MessageName, OnMessage);
            _watched = _session;
            _watched.RemovedFromSession += OnRemoved;
            _watched.Deleted += OnRemoved;
        }

        void Detach()
        {
            if (_net != null && _net.CustomMessagingManager != null) _net.CustomMessagingManager.UnregisterNamedMessageHandler(MessageName);
            if (_watched == null) return;
            _watched.RemovedFromSession -= OnRemoved;
            _watched.Deleted -= OnRemoved;
            _watched = null;
        }

        void OnRemoved()
        {
            if (_session == null) return;
            _connected = false;
            if (!IsHost) TryReconnect();
        }

        void OnClientConnected(ulong clientId)
        {
            // The guest's connection alone is not enough: it counts once its hello was accepted.
        }

        void OnClientDisconnected(ulong clientId)
        {
            if (_session == null) return;
            if (IsHost)
            {
                if (clientId == _guestClient) _connected = false;
                return;
            }
            _connected = false;
            TryReconnect();
        }

        /// <summary>Guest: the connection dropped; try to get back into the session until the host gives up on us.</summary>
        async void TryReconnect()
        {
            if (_reconnecting) return;
            _reconnecting = true;
            int generation = _generation;
            try
            {
                double deadline = Time.realtimeSinceStartupAsDouble + OnlineSession.Grace.TotalSeconds;
                while (generation == _generation && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    await Awaitable.WaitForSecondsAsync(ReconnectEverySeconds);
                    if (generation != _generation) return;
                    try
                    {
                        // A dropped transport is not restarted by ISession.ReconnectAsync while the lobby membership is
                        // still fine, so the guest leaves and joins again by code; the host knows it by its player id.
                        ISession old = _session;
                        string code = old.Code;
                        Detach(); // its "removed" event must not start another reconnect
                        try { await old.LeaveAsync(); }
                        catch (Exception e) { Debug.LogWarning($"[Online] leave before rejoin: {e.Message}"); }
                        ISession again = await JoinOrFindAsync(code);
                        if (generation != _generation)
                        {
                            await again.LeaveAsync();
                            return;
                        }
                        _session = again;
                        _connected = true;
                        Attach();
                        SendHello(); // the host answers with the whole game; a fresh game screen replays it
                        return;
                    }
                    catch (Exception e) { Debug.LogWarning($"[Online] reconnect failed: {e.Message}"); }
                }
                if (generation == _generation) Failed?.Invoke("online.connection_lost");
            }
            finally { _reconnecting = false; }
        }

        // ---- messages: one letter of kind, then JSON ----

        void SendHello()
        {
            var hello = new OnlineHello { playerId = PlayerId, name = LocalName, version = Application.version };
            SendRaw(NetworkManager.ServerClientId, 'h', JsonUtility.ToJson(hello));
        }

        /// <summary>The name this player shows to the opponent.</summary>
        public string LocalName { get; set; } = "";

        /// <param name="force">Send even to a client that is not the accepted guest (to tell it why it is turned away).</param>
        void SendRaw(ulong to, char kind, string body, bool force = false)
        {
            if (_net == null || !_net.IsListening || to == ulong.MaxValue || _net.CustomMessagingManager == null) return;
            if (IsHost && !_connected && !force) return; // the log keeps everything for the guest's return
            string text = kind + body;
            using (var writer = new FastBufferWriter(256, Allocator.Temp, MaxMessageBytes))
            {
                writer.WriteValueSafe(text);
                _net.CustomMessagingManager.SendNamedMessage(MessageName, to, writer, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }

        void OnMessage(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out string text);
            if (string.IsNullOrEmpty(text) || _session == null) return;
            string body = text.Substring(1);
            try
            {
                switch (text[0])
                {
                    case 'h' when IsHost: OnHello(sender, JsonUtility.FromJson<OnlineHello>(body)); break;
                    case 's' when !IsHost: OnSetup(JsonUtility.FromJson<OnlineSetup>(body)); break;
                    case 'r' when !IsHost: OnRejected(body); break;
                    case 'e':
                        if (IsHost && sender != _guestClient) return;
                        Deliver(JsonUtility.FromJson<NetEvent>(body));
                        break;
                }
            }
            catch (Exception e) { Debug.LogException(e); }
        }

        void Deliver(NetEvent e)
        {
            if (_received != null) _received(e);
            else _early.Add(e);
        }

        void OnHello(ulong sender, OnlineHello hello)
        {
            if (hello == null) return;
            if (hello.version != Application.version)
            {
                SendRaw(sender, 'r', "online.version_mismatch", force: true);
                return;
            }
            if (_guestPlayerId != null && hello.playerId != _guestPlayerId)
            {
                SendRaw(sender, 'r', "online.session_full", force: true);
                return;
            }
            bool first = _guestPlayerId == null;
            _guestPlayerId = hello.playerId;
            _guestClient = sender;
            _connected = true;
            if (first)
            {
                _setup = GuestArrived?.Invoke(string.IsNullOrWhiteSpace(hello.name) ? null : hello.name.Trim());
                if (_setup == null) return;
            }
            SendGame();
        }

        /// <summary>Host → guest: the setup, the whole log and the clocks now.</summary>
        void SendGame()
        {
            OnlineSetup setup = _setup.Clone();
            OnlineSession game = Game;
            setup.logLength = game?.Log.Count ?? 0;
            SendRaw(_guestClient, 's', JsonUtility.ToJson(setup));
            if (game == null) return;
            foreach (NetEvent e in game.Log) Send(e);
            Send(game.ClockNow());
        }

        void OnSetup(OnlineSetup setup)
        {
            if (setup == null) return;
            _setup = setup;
            _early.Clear(); // a new copy of the log follows
            SetupReceived?.Invoke(setup);
        }

        async void OnRejected(string reasonKey)
        {
            await LeaveAsync();
            Failed?.Invoke(reasonKey);
        }
    }
}
