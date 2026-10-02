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

        OnlineService()
        {
            Social = new OnlineSocial(SendSocial) { NameOf = side => Game?.Player(side).Name };
            Social.RematchAgreed += StartRematch;
        }

        ISession _session;
        NetworkManager _net;
        OnlineSetup _setup;
        string _guestPlayerId;
        ulong _guestClient = ulong.MaxValue;
        bool _connected;
        Action<NetEvent> _received;
        readonly List<NetEvent> _early = new List<NetEvent>();
        /// <summary>Bumped on leave: async work of an older session must not touch the new one.</summary>
        int _generation;

        public bool IsHost { get; private set; }
        public bool InSession => _session != null;
        public string Code => _session?.Code;

        /// <summary>Host: a guest came for the first time. Start the game screen (synchronously) and return the setup to send.</summary>
        public Func<string, OnlineSetup> GuestArrived;

        /// <summary>The running game (either role): a (re)joining guest gets its whole log; a guest that takes over promotes it.</summary>
        public OnlineSession Game { get; set; }

        /// <summary>Guest: the host sent the game (first time or after a reconnect). Start a fresh game screen synchronously.</summary>
        public event Action<OnlineSetup> SetupReceived;

        /// <summary>Something the player should read: the localized key of a failure (rejected, connection lost for good).</summary>
        public event Action<string> Failed;

        /// <summary>Chat, reactions and rematch requests of this session; they outlive the game screens.</summary>
        public OnlineSocial Social { get; }

        /// <summary>Host: both players agreed on a rematch. Start the game screen (synchronously); the setup goes to the guest next.</summary>
        public event Action<OnlineSetup> RematchStarting;

        /// <summary>This device's side in the current game.</summary>
        Side LocalSide => IsHost ? _setup.HostSide : _setup.HostSide.Opponent();

        bool GameOverHere => Game != null && Game.Phase == SessionPhase.GameOver;

        bool SendSocial(SocialMessage m) =>
            _session != null && _connected && SendRaw(IsHost ? _guestClient : NetworkManager.ServerClientId, 'c', JsonUtility.ToJson(m));

        /// <summary>
        /// Asks for a rematch, or accepts the opponent's. False when the opponent cannot be reached: then nothing changes,
        /// so an opponent's request stays open for when they are back.
        /// </summary>
        public bool RequestRematch() => _setup != null && _connected && Social.RequestRematch(IsHost, GameOverHere);

        /// <summary>
        /// Host: a new game between the same players, colours swapped, same rules and clock. This device starts its
        /// screen first (it becomes <see cref="Game"/>), then the guest gets the setup like a joining guest does.
        /// </summary>
        void StartRematch()
        {
            if (!IsHost || _setup == null || !GameOverHere || !_connected) return;
            OnlineSetup next = _setup.Clone();
            next.hostSide = 1 - next.hostSide;
            (next.whiteName, next.blackName) = (next.blackName, next.whiteName);
            next.logLength = 0;
            _setup = next;
            Social.ResetRematch();
            OnlineSession finished = Game;
            RematchStarting?.Invoke(next);
            if (Game != finished) SendGame(); // else no screen took the new game here: the guest keeps the old one
        }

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

        const string HeartbeatKey = "hb";
        const float HeartbeatSeconds = 5f;
        /// <summary>Without a successful call to the service for this long, this device counts as offline.</summary>
        const float OfflineAfterSeconds = 12f;
        /// <summary>A guest that cannot get back for this long gives up (and keeps the game it has).</summary>
        const float GiveUpSeconds = 180f;

        static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>Kept: a dropped guest, or a dropped old host, comes back by it.</summary>
        string _code;
        /// <summary>Guest: who hosts; after taking the game over this is the player let back in.</summary>
        string _hostPlayerId;
        /// <summary>Last successful call to the service (heartbeat, refresh, join).</summary>
        double _lastOnline;
        /// <summary>This device is getting its own connection back: it must not judge the opponent meanwhile.</summary>
        bool _recovering;
        /// <summary>Nobody else can run the game any more (migration failed): this device keeps it and the grace decides.</summary>
        bool _orphaned;
        bool _saidHello;
        /// <summary>Guest: left the session to join again, and the join has not worked yet.</summary>
        bool _left;

        /// <summary>
        /// This device reaches the service: connected as a guest, or a call to the service (heartbeat, refresh, keep-alive)
        /// succeeded a moment ago. Only then may the game judge that the opponent left.
        /// </summary>
        public bool Online =>
            _session != null && !_recovering && ((!IsHost && _connected) || Now - _lastOnline < OfflineAfterSeconds);

        static async Task SignInAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized) await UnityServices.InitializeAsync();
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        /// <summary>This player's Unity id (stable on this device / browser profile); the key for friends later on.</summary>
        public static string PlayerId => AuthenticationService.Instance.IsSignedIn ? AuthenticationService.Instance.PlayerId : null;

        static NetworkOptions SecureWebSockets => new NetworkOptions { RelayProtocol = RelayProtocol.WSS };

        /// <summary>
        /// Both devices keep the game's log themselves, so the session's migration data carries nothing: what is used is
        /// the host election and the network restart on the new host that come with host migration.
        /// </summary>
        sealed class NoMigrationData : IMigrationDataHandler
        {
            public static readonly NoMigrationData Instance = new NoMigrationData();
            public byte[] Generate() => new byte[1];
            public void Apply(byte[] migrationData) { }
        }

        static T WithMigration<T>(T options) where T : BaseSessionOptions =>
            options.WithNetworkOptions(SecureWebSockets)
                   .WithHostMigration(NoMigrationData.Instance, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(5));

        /// <summary>Opens a private session and returns its join code. The game starts when a guest says hello.</summary>
        public async Task<string> HostAsync()
        {
            await LeaveAsync();
            int generation = _generation;
            await SignInAsync();
            EnsureNetworkManager();
            SessionOptions options = WithMigration(new SessionOptions { MaxPlayers = 2, IsPrivate = true }.WithRelayNetwork());
            IHostSession session = await MultiplayerService.Instance.CreateSessionAsync(options);
            if (generation != _generation)
            {
                await session.DeleteAsync(); // cancelled while it was being created
                return null;
            }
            IsHost = true;
            _session = session;
            _code = session.Code;
            _lastOnline = Now;
            Attach();
            Heartbeat(generation);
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
            BecomeGuestOf(session);
        }

        void BecomeGuestOf(ISession session)
        {
            IsHost = false;
            _session = session;
            _code = session.Code;
            _hostPlayerId = session.Host;
            _guestPlayerId = null;
            _guestClient = ulong.MaxValue;
            _connected = true;
            _recovering = false;
            _left = false;
            _lastOnline = Now;
            Attach();
            SendHello();
        }

        static async Task<ISession> JoinOrFindAsync(string code)
        {
            try
            {
                return await MultiplayerService.Instance.JoinSessionByCodeAsync(code, WithMigration(new JoinSessionOptions()));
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
            _hostPlayerId = null;
            _guestClient = ulong.MaxValue;
            _connected = false;
            _recovering = false;
            _orphaned = false;
            _saidHello = false;
            _left = false;
            _code = null;
            _early.Clear();
            Social.Clear();
            Game = null;
            Detach();
            if (session == null) return;
            try
            {
                if (host && session.IsHost) await session.AsHost().DeleteAsync();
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
            _net.OnTransportFailure += OnTransportFailure;
        }

        /// <summary>The session whose events this service listens to.</summary>
        ISession _watched;

        void Attach()
        {
            Detach();
            CustomMessagingManager messages = _net.CustomMessagingManager;
            if (messages != null)
            {
                messages.UnregisterNamedMessageHandler(MessageName);
                messages.RegisterNamedMessageHandler(MessageName, OnMessage);
            }
            _watched = _session;
            _watched.RemovedFromSession += OnRemoved;
            _watched.Deleted += OnRemoved;
            _watched.SessionHostChanged += OnHostChanged;
            _watched.SessionMigrated += OnMigrated;
            _watched.Network.MigrationFailed += OnMigrationFailed;
        }

        void Detach()
        {
            if (_net != null && _net.CustomMessagingManager != null) _net.CustomMessagingManager.UnregisterNamedMessageHandler(MessageName);
            if (_watched == null) return;
            _watched.RemovedFromSession -= OnRemoved;
            _watched.Deleted -= OnRemoved;
            _watched.SessionHostChanged -= OnHostChanged;
            _watched.SessionMigrated -= OnMigrated;
            _watched.Network.MigrationFailed -= OnMigrationFailed;
            _watched = null;
        }

        /// <summary>Host: "still here" every few seconds. The guest tells by it whether the host or its own link is down.</summary>
        async void Heartbeat(int generation)
        {
            int beat = 0;
            while (generation == _generation && IsHost && _session != null && !_orphaned)
            {
                try
                {
                    IHostSession host = _session.AsHost();
                    host.SetProperty(HeartbeatKey, new SessionProperty((++beat).ToString(), VisibilityPropertyOptions.Member));
                    await host.SavePropertiesAsync();
                    _lastOnline = Now;
                }
                catch (Exception e) { Debug.LogWarning($"[Online] heartbeat: {e.Message}"); }
                await Awaitable.WaitForSecondsAsync(HeartbeatSeconds);
            }
        }

        string HostBeat => _session != null && _session.Properties.TryGetValue(HeartbeatKey, out SessionProperty p) ? p.Value : null;

        void OnClientConnected(ulong clientId)
        {
            // Guest: the network came back by itself (the host restarted its relay): say hello again to get the game.
            if (_session != null && !IsHost && clientId == _net.LocalClientId)
            {
                _connected = true;
                if (!_saidHello) SendHello();
            }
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
            _saidHello = false;
            RecoverAsGuest();
        }

        void OnTransportFailure()
        {
            if (_session == null) return;
            _connected = false;
            _saidHello = false;
            if (IsHost) RecoverAsHost();
            else RecoverAsGuest();
        }

        void OnRemoved()
        {
            if (_session == null) return;
            _connected = false;
            if (IsHost) RecoverAsHost();
            else RecoverAsGuest();
        }

        void OnHostChanged(string newHostId)
        {
            if (_session == null) return;
            // The game went to the other device while this one was away: stop this copy at once, then join as a guest.
            if (IsHost && newHostId != PlayerId) Demote();
        }

        /// <summary>Old host: this copy stops right away (no moves, clock or judging); recovery then joins the new host.</summary>
        void Demote()
        {
            if (!IsHost) return;
            IsHost = false;
            Game?.Suspend(); // the new host sends the game as it is now
            Game = null;
            RecoverAsHost();
        }

        /// <summary>Guest: the service made this device the host (the old one was gone) and restarted the network here.</summary>
        void OnMigrated()
        {
            if (_session == null || IsHost || !_session.IsHost) return;
            Debug.Log("[Online] the opponent's device was gone: this device runs the game now");
            IsHost = true;
            _guestPlayerId = _hostPlayerId; // the old host may come back as the guest
            if (_setup != null) _setup.hostSide = 1 - _setup.hostSide; // this device's side hosts now
            _guestClient = ulong.MaxValue;
            _connected = false;
            _recovering = false;
            _lastOnline = Now;
            Attach(); // the network was restarted as a host: register the messages again
            Game?.PromoteToHost();
            Heartbeat(_generation);
        }

        /// <summary>
        /// A migration step failed. Elected here but the network could not start: nobody else can run the game, so this
        /// device keeps it, and the grace decides only while a keep-alive call proves this device is online. Not elected
        /// (joining the new host failed): recover as a guest.
        /// </summary>
        void OnMigrationFailed(SessionError error)
        {
            if (_session == null || IsHost) return;
            Debug.LogWarning($"[Online] host migration failed: {error}");
            if (!_session.IsHost)
            {
                _connected = false;
                RecoverAsGuest();
                return;
            }
            IsHost = true;
            _orphaned = true;
            _recovering = false;
            Game?.PromoteToHost();
            KeepAlive(_generation);
        }

        /// <summary>Orphaned game: proves now and then that this device still reaches the service.</summary>
        async void KeepAlive(int generation)
        {
            while (generation == _generation && _orphaned)
            {
                try
                {
                    await MultiplayerService.Instance.GetJoinedSessionIdsAsync();
                    if (generation != _generation) return;
                    _lastOnline = Now;
                }
                catch (Exception e) { Debug.LogWarning($"[Online] keep-alive: {e.Message}"); }
                await Awaitable.WaitForSecondsAsync(HeartbeatSeconds);
            }
        }

        static bool IsGone(Exception e) =>
            e is SessionException se && (se.Error == SessionError.SessionDeleted || se.Error == SessionError.NotAuthorized || se.Error == SessionError.Forbidden);

        /// <summary>
        /// Guest: the connection dropped. Never leave the session while the host may be gone (then nobody would be left to
        /// take the game over): if the host's heartbeat goes on, only this device's link dropped and it joins again;
        /// if the heartbeat stops, the service will hand the game to this device (<see cref="OnMigrated"/>).
        /// Every await is followed by a generation check: leaving or a new session ends this recovery.
        /// </summary>
        async void RecoverAsGuest()
        {
            if (_recovering) return;
            _recovering = true;
            int generation = _generation;
            try
            {
                double giveUp = Now + GiveUpSeconds;
                string lastBeat = HostBeat;
                while (generation == _generation && !IsHost && !_connected)
                {
                    await Awaitable.WaitForSecondsAsync(ReconnectEverySeconds);
                    if (generation != _generation || IsHost || _connected) return;
                    if (Now > giveUp)
                    {
                        // No election and no way back: the game stays as it is (no result is invented here).
                        Failed?.Invoke("online.connection_lost");
                        return;
                    }
                    if (_left)
                    {
                        if (await RejoinAsync(generation)) return; // left already: only joining again helps
                        continue;
                    }
                    ISession session = _session;
                    bool member = true;
                    try
                    {
                        await session.RefreshAsync();
                        if (generation != _generation) return;
                        _lastOnline = Now;
                    }
                    catch (Exception e)
                    {
                        if (generation != _generation) return;
                        if (!IsGone(e))
                        {
                            Debug.LogWarning($"[Online] still offline: {e.Message}");
                            continue; // this device's own connection is down: keep waiting
                        }
                        member = false; // removed while away
                    }
                    if (member && session.IsHost) return; // elected: OnMigrated takes it from here
                    string beat = HostBeat;
                    bool hostAlive = beat != lastBeat;
                    lastBeat = beat;
                    if ((hostAlive || !member) && await RejoinAsync(generation)) return;
                }
            }
            finally
            {
                if (generation == _generation) _recovering = false;
            }
        }

        /// <summary>
        /// Leave (once) and join again by code: a guest whose own link dropped, or an old host coming back as the new
        /// host's guest. The host knows this player by its id and sends the game. True when done or no longer relevant.
        /// </summary>
        async Task<bool> RejoinAsync(int generation)
        {
            string code = _code;
            if (!_left)
            {
                ISession old = _session;
                Detach(); // its "removed" event must not start another recovery
                try { await old.LeaveAsync(); }
                catch (Exception e) { Debug.LogWarning($"[Online] leave before rejoin: {e.Message}"); }
                if (generation != _generation) return true;
                _left = true; // from here on only joining again helps
            }
            try
            {
                ISession again = await JoinOrFindAsync(code);
                if (generation != _generation)
                {
                    await again.LeaveAsync();
                    return true;
                }
                BecomeGuestOf(again);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Online] rejoin failed: {e.Message}");
                return generation != _generation;
            }
        }

        /// <summary>
        /// Host: its own connection dropped (or it was just demoted). Still the host: restart the relay (the guest's
        /// network follows by itself). Not the host any more: come back as the new host's guest.
        /// </summary>
        async void RecoverAsHost()
        {
            if (_recovering) return;
            _recovering = true;
            int generation = _generation;
            try
            {
                while (generation == _generation)
                {
                    await Awaitable.WaitForSecondsAsync(ReconnectEverySeconds);
                    if (generation != _generation) return;
                    if (!IsHost || _left)
                    {
                        if (await RejoinAsync(generation)) return;
                        continue;
                    }
                    ISession session = _session;
                    try
                    {
                        await session.RefreshAsync();
                        if (generation != _generation) return;
                        _lastOnline = Now;
                    }
                    catch (Exception e)
                    {
                        if (generation != _generation) return;
                        Debug.LogWarning($"[Online] host offline: {e.Message}");
                        if (IsGone(e)) Demote(); // removed while away: the game (if any) is elsewhere now
                        continue;
                    }
                    if (!session.IsHost)
                    {
                        Demote();
                        continue;
                    }
                    try
                    {
                        IHostSessionNetwork network = session.AsHost().Network;
                        await network.StopNetworkAsync();
                        if (generation != _generation) return;
                        await network.StartRelayNetworkAsync(RelayNetworkOptions.Default);
                        if (generation != _generation) return;
                        Attach();
                        return;
                    }
                    catch (Exception e) { Debug.LogWarning($"[Online] relay restart failed: {e.Message}"); }
                }
            }
            finally
            {
                if (generation == _generation) _recovering = false;
            }
        }

        // ---- messages: one letter of kind, then JSON ----

        void SendHello()
        {
            var hello = new OnlineHello { playerId = PlayerId, name = LocalName, version = Application.version };
            SendRaw(NetworkManager.ServerClientId, 'h', JsonUtility.ToJson(hello));
            _saidHello = true;
        }

        /// <summary>The name this player shows to the opponent.</summary>
        public string LocalName { get; set; } = "";

        /// <param name="force">Send even to a client that is not the accepted guest (to tell it why it is turned away).</param>
        /// <returns>True when the message went out.</returns>
        bool SendRaw(ulong to, char kind, string body, bool force = false)
        {
            if (_net == null || !_net.IsListening || to == ulong.MaxValue || _net.CustomMessagingManager == null) return false;
            if (IsHost && !_connected && !force) return false; // the log keeps everything for the guest's return
            string text = kind + body;
            using (var writer = new FastBufferWriter(256, Allocator.Temp, MaxMessageBytes))
            {
                writer.WriteValueSafe(text);
                _net.CustomMessagingManager.SendNamedMessage(MessageName, to, writer, NetworkDelivery.ReliableFragmentedSequenced);
            }
            return true;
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
                    case 'c':
                        if ((IsHost && sender != _guestClient) || _setup == null) return;
                        Social.Receive(JsonUtility.FromJson<SocialMessage>(body), LocalSide.Opponent(), IsHost, GameOverHere);
                        break;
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
            Social.ResetRematch(); // a rematch, or the game sent again after a reconnect: an open request is void
            SetupReceived?.Invoke(setup);
        }

        async void OnRejected(string reasonKey)
        {
            await LeaveAsync();
            Failed?.Invoke(reasonKey);
        }
    }
}
