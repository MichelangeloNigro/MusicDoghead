(() => {
  'use strict';
  const storage = { device: 'dogbeat.companion.deviceId', username: 'dogbeat.companion.username', volume: 'dogbeat.companion.phoneVolume', leaderboardView: 'dogbeat.companion.leaderboardView', weeklyMode: 'dogbeat.companion.weeklyMode' };
  const adminTokenStorage = 'dogbeat.companion.adminToken';
  const $ = id => document.getElementById(id);
  const storedVolume = Number(localStorage.getItem(storage.volume) ?? 1);
  const initialJoinToken = new URLSearchParams(location.search).get('join') || '';
  const app = {
    deviceId: localStorage.getItem(storage.device) || createDeviceId(),
    username: (localStorage.getItem(storage.username) || '').toUpperCase(),
    joinToken: initialJoinToken,
    isCurrentPlayer: false,
    isRegistered: validUsername((localStorage.getItem(storage.username) || '').toUpperCase()),
    joinError: '',
    state: null,
    tracks: [],
    difficulty: 'medium',
    connected: false,
    youtubeEnabled: false,
    listenEnabled: false,
    phoneVolume: Number.isFinite(storedVolume) ? Math.max(0, Math.min(1, storedVolume)) : 1,
    events: null,
    leaderboardTimer: null,
    profile: null,
    animationSkins: [],
    defaultSkinId: '',
    selectedSkinId: '',
    dogAnimationTimer: null,
    dogAnimationState: '',
    dogAnimationFrame: 0,
    dogFailedStates: new Set(),
    leaderboardView: localStorage.getItem(storage.leaderboardView) || 'all',
    animationStates: [],
    profileAttempts: [],
    scoreFilter: 'all',
    weeklyMode: localStorage.getItem(storage.weeklyMode) === 'all' ? 'all' : 'best',
    weeklyEndsAt: 0,
    adminToken: sessionStorage.getItem(adminTokenStorage) || '',
    adminTab: 'people',
    adminUserTab: 'overview',
    adminUsername: '',
    adminUserRuns: [],
    notifications: [],
    unreadNotifications: 0
  };
  localStorage.setItem(storage.device, app.deviceId);

  function createDeviceId() {
    if (window.crypto && window.crypto.randomUUID) return window.crypto.randomUUID();
    return 'device-' + Date.now().toString(36) + '-' + Math.random().toString(36).slice(2, 12);
  }
  function validUsername(value) { return /^[A-Z0-9]{5}$/.test((value || '').trim().toUpperCase()); }
  function query(path, values = {}) {
    const url = new URL(path, location.origin);
    url.searchParams.set('deviceId', app.deviceId);
    Object.entries(values).forEach(([key, value]) => { if (value !== undefined && value !== '') url.searchParams.set(key, value); });
    return url.pathname + url.search;
  }
  async function api(path, options = {}) {
    const headers = {};
    if (options.body) headers['Content-Type'] = 'application/json';
    if (path.startsWith('/api/admin/') && app.adminToken) headers['X-Admin-Token'] = app.adminToken;
    const response = await fetch(query(path, options.query), {
      method: options.method || 'GET',
      headers,
      body: options.body ? JSON.stringify({ deviceId: app.deviceId, ...options.body }) : undefined,
      cache: 'no-store'
    });
    const data = await response.json().catch(() => ({ error: 'Invalid response from game.' }));
    if (!response.ok) {
      if (response.status === 401 && path.startsWith('/api/admin/') && path !== '/api/admin/login') clearAdminSession();
      throw new Error(data.error || `Request failed (${response.status})`);
    }
    return data;
  }
  function setConnected(value) {
    app.connected = value;
    $('connectionDot').classList.toggle('offline', !value);
    $('connectionDot').title = value ? 'Connected' : 'Disconnected';
    $('connectionStatus').textContent = value ? 'Connected' : 'Offline';
  }
  async function register(username) {
    const normalized = username.trim().toUpperCase();
    if (!validUsername(normalized)) throw new Error('Use exactly 5 letters or numbers.');
    const result = await api('/api/register-user', { method: 'POST', body: { username: normalized } });
    app.username = result.username;
    app.isRegistered = true;
    localStorage.setItem(storage.username, app.username);
    updateIdentity();
    await Promise.all([loadNotifications(), loadNotificationSettings()]);
    return result;
  }
  async function claimSessionIfPresent() {
    if (!app.joinToken) return false;
    const result = await api('/api/session/join', { method: 'POST', body: { username: app.username, joinToken: app.joinToken } });
    app.isCurrentPlayer = Boolean(result.isCurrentPlayer);
    app.joinError = '';
    app.joinToken = '';
    history.replaceState({}, document.title, location.pathname);
    renderSession();
    return app.isCurrentPlayer;
  }
  async function refreshSession() {
    try { app.isCurrentPlayer = Boolean((await api('/api/session')).isCurrentPlayer); }
    catch (_) { app.isCurrentPlayer = false; }
    renderSession();
  }
  function renderSession() {
    $('sessionBadge').textContent = app.isCurrentPlayer ? `ACTIVE PLAYER · ${app.username}` : app.joinError ? 'QR LOGIN FAILED · RESCAN' : app.isRegistered ? `REGISTERED · ${app.username}` : 'ANONYMOUS SPECTATOR';
    $('sessionBadge').classList.toggle('spectator', !app.isCurrentPlayer);
    $('playerSession').textContent = app.isCurrentPlayer ? `Active as ${app.username}` : app.isRegistered ? `Registered as ${app.username}` : 'Anonymous spectator';
    $('logoutPlayer').classList.toggle('hidden', !app.isCurrentPlayer);
  }
  function updateIdentity() {
    $('menuUsername').textContent = app.username || '-----';
    $('scoresUsername').textContent = app.username || '-----';
    $('settingsUsername').value = app.username || '';
    $('profileUsername').textContent = app.username || '-----';
    const initial = app.username ? app.username[0] : '?';
    $('headerAvatarFallback').textContent = initial;
    $('profileAvatarFallback').textContent = initial;
    $('deviceId').textContent = app.deviceId.length > 18 ? `${app.deviceId.slice(0, 8)}…${app.deviceId.slice(-6)}` : app.deviceId;
    const isAdminIdentity = String(app.username || '').toUpperCase() === 'MICHE';
    $('adminMenuButton').classList.toggle('hidden', !isAdminIdentity);
    if (!isAdminIdentity) clearAdminSession();
  }
  function formatTime(seconds) {
    const safe = Math.max(0, Number(seconds) || 0);
    return `${Math.floor(safe / 60)}:${Math.floor(safe % 60).toString().padStart(2, '0')}`;
  }
  function stopDogSequence() {
    if (app.dogAnimationTimer) clearInterval(app.dogAnimationTimer);
    app.dogAnimationTimer = null;
  }
  function hideDogAnimation() {
    stopDogSequence();
    app.dogAnimationState = '';
    $('dog').classList.add('hidden');
    $('dogFrame').classList.add('hidden');
    $('dogFrame').onerror = null;
    $('dogFrame').removeAttribute('src');
  }
  function playDogSequence(requestedState) {
    const resolved = resolveDogAnimation(requestedState);
    if (!resolved || !resolved.frames.length || app.dogFailedStates.has(resolved.key)) {
      hideDogAnimation();
      return;
    }
    if (app.dogAnimationState === resolved.key && !$('dogFrame').classList.contains('hidden')) return;
    stopDogSequence();
    app.dogAnimationState = resolved.key;
    app.dogAnimationFrame = 0;
    const image = $('dogFrame');
    image.onerror = () => {
      app.dogFailedStates.add(resolved.key);
      playDogSequence(requestedState);
    };
    $('dog').classList.remove('hidden');
    image.classList.remove('hidden');
    image.src = resolved.frames[0];
    if (resolved.frames.length > 1) {
      app.dogAnimationTimer = setInterval(() => {
        app.dogAnimationFrame = (app.dogAnimationFrame + 1) % resolved.frames.length;
        image.src = resolved.frames[app.dogAnimationFrame];
      }, Math.max(16, Math.round(1000 / resolved.fps)));
    }
  }

  function skinById(id) { return app.animationSkins.find(skin => skin.id === id); }
  function stateFromSkin(skin, stateId) { return skin && (skin.states || []).find(state => state.id === stateId); }
  function normalizeDogState(state) {
    const value = String(state || '').trim().toLowerCase().replace(/[^a-z0-9_-]/g, '');
    return value || 'sleeping';
  }
  function hasUsableFrames(skin) {
    return Boolean(skin && Array.isArray(skin.states) && skin.states.some(state => Array.isArray(state.frames) && state.frames.length));
  }
  function fallbackStatesFor(requested) {
    const fallbacks = {
      running: ['running', 'standing', 'sleeping'],
      standing: ['standing', 'sleeping'],
      sleeping: ['sleeping', 'standing'],
      global_record: ['global_record', 'highscore', 'standing', 'sleeping'],
      personal_best: ['personal_best', 'highscore', 'standing', 'sleeping'],
      highscore: ['highscore', 'standing', 'sleeping']
    };
    return [...new Set(fallbacks[requested] || [requested, 'standing', 'sleeping'])];
  }
  function resolveDogAnimation(requestedState) {
    const requested = normalizeDogState(requestedState);
    const compatible = fallbackStatesFor(requested);
    const attempts = [];
    const seen = new Set();
    function addSkinStates(skin) {
      if (!hasUsableFrames(skin) || seen.has(skin.id)) return;
      seen.add(skin.id);
      compatible.forEach(state => attempts.push([skin, state]));
    }
    addSkinStates(skinById(app.selectedSkinId));
    addSkinStates(skinById(app.defaultSkinId));
    app.animationSkins.filter(skin => skin && skin.isDefault).forEach(addSkinStates);
    for (const [skin, stateId] of attempts) {
      const state = stateFromSkin(skin, stateId);
      if (state && Array.isArray(state.frames) && state.frames.length) {
        const key = `${skin.id}:${stateId}`;
        if (!app.dogFailedStates.has(key)) return { key, frames: state.frames, fps: Math.max(1, Math.min(60, Number(state.fps || skin.fps) || 10)) };
      }
    }
    return null;
  }

  function preloadDogFrames() {
    const seen = new Set();
    [skinById(app.selectedSkinId), skinById(app.defaultSkinId)]
      .filter(Boolean)
      .forEach(skin => (skin.states || []).forEach(state => (state.frames || []).forEach(url => {
        if (!url || seen.has(url)) return;
        seen.add(url);
        const frame = new Image();
        frame.src = url;
      })));
  }

  async function loadAnimationStates() {
    const fallback = [
      { id: 'sleeping', label: 'Sleeping / idle', description: 'Used when the arcade is idle and no song is selected.', displayedWhere: 'Companion Home idle state', triggeredBy: 'dogState sleeping', normalUploadOption: true, userVisible: true, currentlyUsed: true },
      { id: 'standing', label: 'Standing / ready', description: 'Used when a song is selected but not playing.', displayedWhere: 'Companion Home while browsing tracks', triggeredBy: 'dogState standing', normalUploadOption: true, userVisible: true, currentlyUsed: true },
      { id: 'running', label: 'Running / gameplay', description: 'Used while gameplay is active.', displayedWhere: 'Companion Home during gameplay', triggeredBy: 'dogState running', normalUploadOption: true, userVisible: true, currentlyUsed: true },
      { id: 'highscore', label: 'High Score', description: 'Generic High Score screen presentation animation.', displayedWhere: 'Arcade High Score screen', triggeredBy: 'High Score screen presentation fallback', normalUploadOption: true, userVisible: true, currentlyUsed: true },
      { id: 'personal_best', label: 'Personal Best', description: 'Used when a registered active player beats their own saved best.', displayedWhere: 'Arcade High Score screen', triggeredBy: 'registered result with personal best', normalUploadOption: true, userVisible: true, currentlyUsed: true },
      { id: 'global_record', label: 'Global Record', description: 'Used when the current run beats the global high score.', displayedWhere: 'Arcade High Score screen', triggeredBy: 'new global high score', normalUploadOption: true, userVisible: true, currentlyUsed: true }
    ];
    try {
      const data = await api('/api/animation-states');
      app.animationStates = Array.isArray(data.states) && data.states.length ? data.states : fallback;
    } catch (_) { app.animationStates = fallback; }
    app.animationStates = app.animationStates.filter(Boolean);
    renderAnimationStateUi();
  }
  function renderAnimationStateUi() {
    const select = $('customStatePreset');
    if (select) {
      const options = app.animationStates.filter(state => state.userVisible !== false);
      select.replaceChildren(...options.map(state => {
        const option = document.createElement('option');
        option.value = state.id;
        option.textContent = state.label || state.id;
        return option;
      }));
    }
    const list = $('animationStateList');
    if (list) {
      list.innerHTML = app.animationStates.map(state => `<article class="animation-state-card"><strong>${escapeHtml(state.label || state.id)}</strong><code>${escapeHtml(state.id)}</code><p>${escapeHtml(state.description || '')}</p><small><b>Where:</b> ${escapeHtml(state.displayedWhere || '—')}<br><b>Trigger:</b> ${escapeHtml(state.triggeredBy || '—')}<br><b>Status:</b> ${state.currentlyUsed ? 'Currently requested by the game/presentation flow' : 'Catalog-only state'}</small></article>`).join('');
    }
    updateCustomStateUi();
  }
  function updateCustomStateUi() {
    const selected = app.animationStates.find(state => state.id === ($('customStatePreset') && $('customStatePreset').value));
    $('customStateHelp').textContent = selected
      ? `${selected.description} ${selected.displayedWhere ? 'Where: ' + selected.displayedWhere + '.' : ''}`
      : 'Choose where these frames should appear.';
  }

  async function loadDogAnimations() {
    try {
      const catalog = await api('/api/animation-catalog');
      app.animationSkins = catalog && catalog.enabled !== false && Array.isArray(catalog.skins) ? catalog.skins : [];
      const firstUsableSkin = app.animationSkins.find(hasUsableFrames);
      app.defaultSkinId = catalog && catalog.defaultSkinId && skinById(catalog.defaultSkinId)
        ? catalog.defaultSkinId
        : firstUsableSkin ? firstUsableSkin.id : '';
      const requestedSkinId = catalog && catalog.selectedSkinId ? catalog.selectedSkinId : (app.profile && app.profile.selectedSkinId) || app.selectedSkinId;
      app.selectedSkinId = skinById(requestedSkinId) ? requestedSkinId : app.defaultSkinId;
      app.dogFailedStates.clear();
      preloadDogFrames();
      renderAnimationCatalog();
      playDogSequence(app.state && app.state.dogState);
    } catch (_) {
      app.animationSkins = [];
      app.defaultSkinId = '';
      app.selectedSkinId = '';
      hideDogAnimation();
      renderAnimationCatalog();
    }
  }
  function renderState(state) {
    const previous = app.state;
    app.state = state;
    setConnected(true);
    app.isCurrentPlayer = Boolean(state.isCurrentPlayer);
    app.isRegistered = validUsername(state.username);
    renderSession();
    $('gameScreen').textContent = (state.screen || 'unknown').replace(/_/g, ' ');
    const hasTrack = Boolean(state.trackTitle);
    $('nothingPlaying').classList.toggle('hidden', hasTrack);
    $('nowPlaying').classList.toggle('hidden', !hasTrack);
    const liveRunVisible = hasTrack && app.isCurrentPlayer && ['gameplay','pause','track_starting'].includes(state.screen);
    $('liveStats').classList.toggle('hidden', !liveRunVisible);
    $('trackStatsPanel').classList.toggle('hidden', !hasTrack);
    $('sortPanel').classList.toggle('hidden', !app.isCurrentPlayer || !state.canSortTracks);
    $('otherPlayerNotice').classList.toggle('hidden', !state.isPlaying || app.isCurrentPlayer || !app.isRegistered);
    const dogState = normalizeDogState(state.dogState);
    $('dog').setAttribute('aria-label', dogState === 'running' ? 'Dog running' : dogState === 'standing' ? 'Dog ready for selected track' : 'Dog sleeping');
    playDogSequence(dogState);
    const stateDifficulty = String(state.difficulty || '').toLowerCase();
    if (['easy','medium','hard'].includes(stateDifficulty) &&
        (!previous || previous.trackId !== state.trackId || previous.difficulty !== state.difficulty)) {
      app.difficulty = stateDifficulty;
      document.querySelectorAll('.difficulty-buttons button').forEach(button =>
        button.classList.toggle('active', button.dataset.difficulty === app.difficulty));
      if (state.trackId && Array.from($('trackSelect').options).some(option => option.value === state.trackId))
        $('trackSelect').value = state.trackId;
    }
    if (hasTrack) {
      $('trackContext').textContent = state.isPlaying || ['gameplay','pause','track_starting'].includes(state.screen)
        ? 'NOW PLAYING'
        : ['results','name_entry','leaderboard'].includes(state.screen) ? 'LAST PLAYED' : 'SELECTED ON ARCADE';
      $('trackTitle').textContent = state.trackTitle;
      $('trackArtist').textContent = state.artist || (state.isPlaying ? 'Playing on the arcade' : state.screen.replace(/_/g, ' '));
      $('difficulty').textContent = state.difficulty || '—';
      $('playbackTime').textContent = formatTime(state.playbackTime);
      $('duration').textContent = formatTime(state.duration);
      $('playbackFill').style.width = `${state.duration > 0 ? Math.min(100, state.playbackTime / state.duration * 100) : 0}%`;
      $('score').textContent = Number(state.score || 0).toLocaleString();
      $('combo').textContent = Number(state.combo || 0).toLocaleString();
      $('rank').textContent = state.rankPosition > 0 ? `#${state.rankPosition}` : '—';
      $('personalBest').textContent = Number(state.personalBest || 0).toLocaleString();
      $('playCount').textContent = Number(state.totalTimesPlayed || 0).toLocaleString();
      $('likeCount').textContent = Number(state.likesTotal || 0).toLocaleString();
      $('likeButton').disabled = !app.isCurrentPlayer || Boolean(state.likedByCurrentDevice);
      $('likeButton').textContent = state.likedByCurrentDevice ? 'Liked' : app.isCurrentPlayer ? 'Like this track' : 'Scan QR to like';
    }
    syncPhoneAudio(state, hasTrack);
    const leaderboardVisible = $('page-leaderboard').classList.contains('active');
    const leaderboardChanged = !previous || previous.trackId !== state.trackId || previous.difficulty !== state.difficulty || previous.screen !== state.screen || previous.score !== state.score;
    if (leaderboardVisible && leaderboardChanged) {
      clearTimeout(app.leaderboardTimer);
      app.leaderboardTimer = setTimeout(renderLeaderboard, 250);
    }
  }
  async function loadCurrentContext() {
    try { renderCurrentContext(await api('/api/current-track-context')); }
    catch (_) {}
  }
  function normalizeLeaderboardView(value) { return value === 'best_per_player' ? 'best_per_player' : 'all'; }
  function entriesForLeaderboardView(entries, view) {
    const list = Array.isArray(entries) ? entries.slice() : [];
    if (normalizeLeaderboardView(view) !== 'best_per_player') return list;
    const best = new Map();
    list.forEach(entry => {
      const key = String(entry.username || 'AAAAA').toUpperCase();
      const current = best.get(key);
      if (!current || Number(entry.score || 0) > Number(current.score || 0)) best.set(key, entry);
    });
    return Array.from(best.values()).sort((a, b) => Number(b.score || 0) - Number(a.score || 0) || String(a.username || '').localeCompare(String(b.username || ''))).map((entry, index) => ({ ...entry, position: index + 1 }));
  }
  function renderLeaderboardRows(target, entries, emptyText) {
    target.innerHTML = entries.length
      ? entries.map(entry => {
        const username = String(entry.username || '').toUpperCase();
        const tag = validUsername(username) ? 'button' : 'div';
        const profile = validUsername(username) ? ` data-public-profile="${escapeHtml(username)}" type="button" aria-label="Open ${escapeHtml(username)} public profile"` : '';
        return `<${tag} class="rank-row ${username === app.username ? 'me' : ''}"${profile}><strong>#${entry.position}</strong><span>${escapeHtml(username || '-----')}</span><span class="points">${Number(entry.score).toLocaleString()}</span></${tag}>`;
      }).join('')
      : emptyCard(emptyText || 'No scores yet.');
  }

  function renderCurrentContext(context) {
    app.isCurrentPlayer = Boolean(context.isActivePlayer);
    app.isRegistered = Boolean(context.isRegisteredUser);
    renderSession();
    const track = context.track;
    const entries = entriesForLeaderboardView(context.leaderboard, app.leaderboardView);
    $('homePersonalBest').classList.toggle('hidden', !app.isRegistered || !track);
    $('historicalBest').textContent = Number(context.userBest || 0).toLocaleString();
    $('historicalRank').textContent = context.userRank > 0 ? `HISTORICAL RANK #${context.userRank}` : 'NO SAVED RANK';
    if (!track) $('homeLeaderboardList').innerHTML = emptyCard('No track selected.');
    else renderLeaderboardRows($('homeLeaderboardList'), entries, 'No scores yet for this difficulty.');
    if (!track) {
      $('infoTitle').textContent = 'No track selected';
      ['infoArtist','infoUploader','infoSourceType','infoSourcePlatform','infoDifficulty','infoDifficulties','infoDuration','infoDate','infoDifficultyPlays','infoTags','infoOriginalSource','infoOriginalTrackId'].forEach(id => { $(id).textContent = '—'; });
      $('infoLikes').textContent = '0'; $('infoPlays').textContent = '0'; $('infoDownloadAllowed').textContent = 'NO';
      $('sourceLink').classList.add('hidden'); $('downloadLink').classList.add('hidden');
      return;
    }
    $('infoTitle').textContent = track.title || 'Untitled track';
    $('infoArtist').textContent = track.artist || '—';
    $('infoUploader').textContent = track.uploaderUsername || '—';
    $('infoSourceType').textContent = track.sourceType || '—';
    $('infoSourcePlatform').textContent = track.sourcePlatform || '—';
    $('infoDifficulty').textContent = (context.difficulty || '—').toUpperCase();
    $('infoDifficulties').textContent = (track.availableDifficulties || []).map(x => String(x).toUpperCase()).join(' / ') || '—';
    $('infoDuration').textContent = formatTime(track.duration);
    $('infoDate').textContent = track.dateAdded || '—';
    $('infoLikes').textContent = Number(track.likesTotal || 0).toLocaleString();
    $('infoPlays').textContent = Number(track.totalTimesPlayed || 0).toLocaleString();
    $('infoDifficultyPlays').textContent = (track.timesPlayedByDifficulty || []).map(x => `${String(x.difficulty).toUpperCase()}: ${x.count}`).join(' · ') || '—';
    $('infoTags').textContent = (track.tags || []).join(', ') || '—';
    $('infoOriginalSource').textContent = track.originalSource || '—';
    $('infoOriginalTrackId').textContent = track.originalTrackId || '—';
    $('infoDownloadAllowed').textContent = context.downloadAllowed ? 'YES' : 'NO';
    const safeSource = safeHttpUrl(context.sourceUrl);
    $('sourceLink').classList.toggle('hidden', !safeSource);
    if (safeSource) {
      $('sourceLink').href = safeSource;
      $('sourceLink').textContent = track.sourcePlatform === 'youtube' ? 'Open YouTube' : 'Open source link';
    } else $('sourceLink').removeAttribute('href');
    $('downloadLink').classList.toggle('hidden', !context.downloadAllowed);
    if (context.downloadAllowed) $('downloadLink').href = query('/api/track-download', { trackId: track.id });
    else $('downloadLink').removeAttribute('href');
  }
  function safeHttpUrl(value) {
    try { const url = new URL(value); return ['http:','https:'].includes(url.protocol) ? url.href : ''; }
    catch (_) { return ''; }
  }
  function audioUrl(trackId) {
    return query('/api/audio', { trackId });
  }
  function syncPhoneAudio(state, hasTrack) {
    const audio = $('spectatorAudio');
    if (!hasTrack || !state.trackId) {
      audio.pause();
      $('audioStatus').textContent = 'Spectator audio will be available when a song starts.';
      return;
    }
    if (audio.dataset.trackId !== state.trackId) {
      audio.pause();
      audio.dataset.trackId = state.trackId;
      audio.src = audioUrl(state.trackId);
      audio.load();
    }
    if (!app.listenEnabled) return;
    if (!state.isPlaying) {
      audio.pause();
      $('audioStatus').textContent = state.screen === 'pause' ? 'Phone audio paused with the game.' : 'Waiting for playback…';
      return;
    }
    if (audio.readyState >= 1 && Math.abs(audio.currentTime - state.playbackTime) > .75) {
      try { audio.currentTime = Math.max(0, Math.min(state.playbackTime, audio.duration || state.duration)); } catch (_) {}
    }
    if (audio.paused) {
      audio.play().then(() => {
        $('audioStatus').textContent = 'Playing spectator audio from the Unity game.';
        $('listenButton').textContent = 'Stop phone audio';
      }).catch(() => {
        app.listenEnabled = false;
        $('audioStatus').textContent = 'Tap “Listen on phone” to allow audio playback.';
        $('listenButton').textContent = 'Listen on phone';
      });
    }
  }
  function openEvents() {
    if (app.events) app.events.close();
    app.events = new EventSource(query('/api/events'));
    app.events.addEventListener('state', event => {
      try { renderState(JSON.parse(event.data)); } catch (_) {}
    });
    app.events.onopen = () => setConnected(true);
    app.events.onerror = () => setConnected(false);
  }
  async function fallbackState() {
    try { renderState(await api('/api/state')); } catch (_) { setConnected(false); }
  }
  function emptyCard(text) { return `<article class="empty-card">${escapeHtml(text)}</article>`; }
  function escapeHtml(value) {
    const node = document.createElement('span'); node.textContent = value == null ? '' : String(value); return node.innerHTML;
  }

  const notificationLabels = {
    title_unlocked: 'Title unlocked', achievement_unlocked: 'Achievement unlocked',
    weekly_score_beaten: 'Weekly score beaten', upload_liked: 'Song liked', admin_announcement: 'Announcement'
  };
  function renderNotifications() {
    const count = Math.max(0, Number(app.unreadNotifications || 0));
    $('notificationCount').textContent = count > 99 ? '99+' : String(count);
    $('notificationCount').classList.toggle('hidden', count === 0);
    $('notificationBell').setAttribute('aria-label', count ? `Open notifications, ${count} unread` : 'Open notifications');
    $('markAllNotificationsRead').disabled = count === 0;
    $('deleteAllNotifications').disabled = app.notifications.length === 0;
    $('notificationList').innerHTML = app.notifications.length ? app.notifications.map(item => {
      const unread = !item.readUtc;
      const date = item.createdUtc ? new Date(item.createdUtc).toLocaleString() : 'Unknown time';
      const action = item.actionType && item.actionType !== 'none'
        ? `<button class="secondary compact-action" type="button" data-notification-action="${escapeHtml(item.actionType)}" data-notification-target="${escapeHtml(item.actionTarget || '')}" data-notification-id="${escapeHtml(item.id)}">Open</button>` : '';
      const read = unread ? `<button class="text-button" type="button" data-notification-read="${escapeHtml(item.id)}">Mark read</button>` : '<span>Read</span>';
      const remove = `<button class="text-button danger-text" type="button" data-notification-delete="${escapeHtml(item.id)}" aria-label="Delete notification">Delete</button>`;
      return `<article class="notification-item ${unread ? 'unread' : ''}" data-notification-item="${escapeHtml(item.id)}"><span class="notification-item-category">${escapeHtml(notificationLabels[item.category] || item.category || 'Notification')}</span><h3>${escapeHtml(item.title)}</h3><p>${escapeHtml(item.message)}</p><footer><time>${escapeHtml(date)}</time>${read}${action}${remove}</footer></article>`;
    }).join('') : '<p class="muted">No notifications yet.</p>';
  }
  async function loadNotifications() {
    if (!app.isRegistered) { app.notifications = []; app.unreadNotifications = 0; renderNotifications(); return; }
    try {
      const data = await api('/api/notifications');
      app.notifications = data.notifications || [];
      app.unreadNotifications = Number(data.unreadCount || 0);
      renderNotifications();
    } catch (_) {}
  }
  async function loadNotificationSettings() {
    if (!app.isRegistered) return;
    try {
      const data = await api('/api/notifications/settings');
      $('notifyTitles').checked = data.titleUnlockedEnabled !== false;
      $('notifyAchievements').checked = data.achievementUnlockedEnabled !== false;
      $('notifyWeekly').checked = data.weeklyScoreBeatenEnabled !== false;
      $('notifyLikes').checked = data.uploadLikedEnabled !== false;
      $('notifyAnnouncements').checked = data.adminAnnouncementEnabled !== false;
    } catch (error) { $('notificationSettingsStatus').textContent = error.message; }
  }
  async function markNotificationRead(id) {
    await api('/api/notifications/read', { method: 'POST', body: { id } });
    await loadNotifications();
  }
  async function deleteNotification(id) {
    await api('/api/notifications/delete', { method: 'POST', body: { id } });
    await loadNotifications();
  }
  function openNotificationAction(type, target) {
    if (type === 'weekly') showPage('weekly');
    else if (type === 'profile') {
      showPage('profile');
      const tab = document.querySelector(`[data-profile-tab="${CSS.escape(target || 'home')}"]`) || document.querySelector('[data-profile-tab="home"]');
      if (tab) tab.click();
    } else if (type === 'track') {
      showPage('leaderboard');
      if ([...$('trackSelect').options].some(option => option.value === target)) $('trackSelect').value = target;
      renderLeaderboard();
    } else if (type === 'url' && /^https?:\/\//i.test(target || '')) window.open(target, '_blank', 'noopener,noreferrer');
    $('notificationPanel').classList.add('hidden');
    $('notificationBell').setAttribute('aria-expanded', 'false');
  }
  function imageWithFallback(url, alt, fallback) {
    return `<img src="${escapeHtml(url)}" alt="${escapeHtml(alt)}" data-image-fallback="${escapeHtml(fallback)}">`;
  }
  document.addEventListener('error', event => {
    const image = event.target;
    if (!(image instanceof HTMLImageElement) || image.dataset.imageFallback === undefined) return;
    const fallback = document.createElement('span');
    fallback.textContent = image.dataset.imageFallback;
    image.replaceWith(fallback);
  }, true);
  function safeExternalUrl(value) {
    try { const url = new URL(value); return url.protocol === 'http:' || url.protocol === 'https:' ? url.href : ''; }
    catch (_) { return ''; }
  }
  async function renderScores() {
    const target = $('scoresList');
    if (!app.isRegistered) { target.innerHTML = emptyCard('Register a 5-character username in Settings to view personal scores.'); return; }
    target.innerHTML = emptyCard('Loading scores…');
    try {
      const data = await api('/api/my-scores');
      target.innerHTML = data.scores.length ? data.scores.map(score => `<article><h3>${escapeHtml(score.trackTitle)}</h3><div class="card-meta"><span>${score.difficulty ? escapeHtml(score.difficulty.toUpperCase()) : 'ALL DIFFICULTIES'}</span><span>RANK #${score.rankPosition}</span><strong>${Number(score.score).toLocaleString()} PTS</strong></div></article>`).join('') : emptyCard(`No leaderboard scores found for ${app.username}.`);
    } catch (error) { target.innerHTML = emptyCard(error.message); }
  }
  async function renderUploads() {
    const target = $('uploadsList');
    if (!app.isRegistered) { target.innerHTML = emptyCard('Register a 5-character username in Settings to view personal uploads.'); return; }
    target.innerHTML = emptyCard('Loading uploads…');
    try {
      const data = await api('/api/my-uploads');
      target.innerHTML = data.uploads.length ? data.uploads.map(track => `<article><h3>${escapeHtml(track.title)}</h3><div class="card-meta"><span>${escapeHtml(track.artist || 'Unknown artist')}</span><span>${escapeHtml((track.availableDifficulties || []).join(' / ').toUpperCase())}</span><span>${escapeHtml(track.sourceType || 'upload')}</span></div></article>`).join('') : emptyCard('Your uploaded tracks will appear here. Upload generation is coming next.');
    } catch (error) { target.innerHTML = emptyCard(error.message); }
  }

  function setProfileAvatar(url) {
    const images = [$('headerAvatar'), $('profileAvatar')];
    const fallbacks = [$('headerAvatarFallback'), $('profileAvatarFallback')];
    if (!url) {
      images.forEach(image => { image.classList.add('hidden'); image.removeAttribute('src'); });
      fallbacks.forEach(item => item.classList.remove('hidden'));
      return;
    }
    const source = `${url}${url.includes('?') ? '&' : '?'}cache=${Date.now()}`;
    images.forEach((image, index) => {
      image.onload = () => { image.classList.remove('hidden'); fallbacks[index].classList.add('hidden'); };
      image.onerror = () => { image.classList.add('hidden'); fallbacks[index].classList.remove('hidden'); };
      image.src = source;
    });
  }

  async function loadProfile() {
    $('avatarButton').disabled = !app.isRegistered;
    $('animationUploadButton').disabled = !app.isRegistered;
    if (!app.isRegistered) {
      app.profile = null;
      setProfileAvatar('');
      $('profileUpdated').textContent = 'Register a username to create a profile.';
      return;
    }
    try {
      const [profile, summary, uploads, scores, achievements, titles] = await Promise.all([
        api('/api/profile'), api('/api/profile/summary'), api('/api/profile/uploads'),
        api('/api/profile/scores'), api('/api/profile/achievements'), api('/api/profile/titles')
      ]);
      app.profile = profile;
      app.selectedSkinId = app.profile.selectedSkinId || app.selectedSkinId;
      $('profileUsername').textContent = app.profile.username || app.username;
      $('profileUpdated').textContent = app.profile.updatedAt ? `Updated ${new Date(app.profile.updatedAt).toLocaleString()}` : 'Profile ready';
      setProfileAvatar(app.profile.avatarUrl || '');
      renderProfileSummary(summary);
      renderProfileUploads(uploads.uploads || []);
      app.profileAttempts = scores.attempts || [];
      renderProfileScores();
      renderAchievements(achievements);
      renderTitles(titles);
    } catch (error) {
      $('profileUpdated').textContent = error.message;
      setProfileAvatar('');
    }
  }

  function renderProfileSummary(summary) {
    const title = summary.selectedTitle || '';
    $('profileSelectedTitle').textContent = title;
    $('profileSelectedTitle').classList.toggle('hidden', !title);
    $('profileFeaturedAchievement').classList.toggle('hidden', !summary.featuredAchievementId);
    $('profileFeaturedAchievement').title = summary.featuredAchievementName || 'Featured achievement';
    $('profileFeaturedAchievement').innerHTML = summary.featuredAchievementIconUrl
      ? imageWithFallback(summary.featuredAchievementIconUrl, '', '\u2605') : '&#9733;';
    const stats = [
      ['Achievements', `${summary.achievementsCollected || 0} / ${summary.totalAchievements || 0}`],
      ['Total plays', summary.totalPlays || 0], ['Clears', summary.totalClears || 0],
      ['Fails', summary.totalFails || 0], ['Quits', summary.totalQuits || 0],
      ['Uploads', summary.totalUploadedTracks || 0], ['Playable uploads', summary.playableUploadedTracks || 0],
      ['Likes received', summary.totalLikesReceived || 0],
      ['Best global rank', Number(summary.bestGlobalRank) > 0 ? `#${summary.bestGlobalRank}` : '--'],
      ['Animation skin', summary.selectedSkinName || 'Default']
    ];
    if (summary.latestScore) stats.push(['Latest score', `${Number(summary.latestScore.score || 0).toLocaleString()} / ${summary.latestScore.trackTitle || 'Unknown track'}`]);
    if (summary.hasWeeklyChallengeData) {
      stats.push(['Weekly rank', Number(summary.weeklyChallengeRank) > 0 ? `#${summary.weeklyChallengeRank}` : '--']);
      stats.push(['Weekly best', Number(summary.weeklyChallengeBestScore || 0).toLocaleString()]);
    }
    $('profileSummaryStats').innerHTML = stats.map(([label, value]) => `<article class="panel"><span>${escapeHtml(label)}</span><strong>${escapeHtml(value)}</strong></article>`).join('');
  }

  function renderProfileUploads(uploads) {
    $('profileUploadsList').innerHTML = uploads.length ? uploads.map(track => {
      const safeSource = safeExternalUrl(track.sourceUrl);
      const source = safeSource ? `<a class="text-link" href="${escapeHtml(safeSource)}" target="_blank" rel="noopener noreferrer">Open source</a>` : '';
      return `<article><h3>${escapeHtml(track.title)}</h3><p>${escapeHtml(track.artist || 'Unknown artist')}</p><div class="card-meta"><span>${escapeHtml((track.availableDifficulties || []).join(' / ').toUpperCase() || 'NO DIFFICULTIES')}</span><span>${escapeHtml(track.sourceType || 'upload')}</span><span>${escapeHtml(track.dateAdded ? new Date(track.dateAdded).toLocaleDateString() : 'Unknown date')}</span><span>${Number(track.plays || 0)} plays</span><span>${Number(track.likes || 0)} likes</span><span>${escapeHtml(track.generationStatus || 'ready')}</span><span>${track.audioAvailable && track.chartAvailable ? 'Files ready' : 'Files unavailable'}</span>${source}</div><details><summary>Open track info</summary><p>${escapeHtml(track.title)} / ${escapeHtml(track.artist || 'Unknown artist')} / ${escapeHtml((track.availableDifficulties || []).join(', ') || 'No generated charts')}</p></details></article>`;
    }).join('') : emptyCard('You have no uploaded tracks yet.');
  }

  function filteredProfileScores() {
    let attempts = [...(app.profileAttempts || [])];
    if (app.scoreFilter === 'cleared') attempts = attempts.filter(x => x.endReason === 'Cleared');
    if (app.scoreFilter === 'unfinished') attempts = attempts.filter(x => x.endReason === 'Failed' || x.endReason === 'Quit');
    if (app.scoreFilter === 'best') {
      const best = new Map();
      attempts.forEach(x => { const key = `${x.trackId}|${x.difficulty}`; if (!best.has(key) || Number(x.score) > Number(best.get(key).score)) best.set(key, x); });
      attempts = [...best.values()];
    }
    return attempts;
  }

  function renderProfileScores() {
    const attempts = filteredProfileScores();
    $('profileScoresList').innerHTML = attempts.length ? attempts.map(run => `<article><h3>${escapeHtml(run.trackTitle || run.trackId || 'Unknown track')}</h3><div class="card-meta"><span>${escapeHtml((run.difficulty || '').toUpperCase())}</span><strong>${Number(run.score || 0).toLocaleString()} PTS</strong><span>${escapeHtml(run.endReason || 'Aborted')} / ${Math.round(Number(run.progressNormalized || 0) * 100)}%</span><span>${run.rankPosition > 0 ? `Rank #${run.rankPosition}` : 'No leaderboard rank'}</span><span>${escapeHtml(run.timestampUtc ? new Date(run.timestampUtc).toLocaleString() : 'Unknown time')}</span></div><div class="run-details"><span>Max combo ${Number(run.maxCombo || 0)}</span><span>P ${Number(run.perfectCount || 0)}</span><span>G ${Number(run.goodCount || 0)}</span><span>B ${Number(run.badCount || 0)}</span><span>M ${Number(run.missCount || 0)}</span>${run.isGlobalRecord ? '<b>Global record</b>' : run.isPersonalBest ? '<b>Personal best</b>' : ''}</div></article>`).join('') : emptyCard('No attempts match this filter.');
  }

  function renderAchievements(data) {
    const items = data.items || [];
    $('achievementGrid').innerHTML = items.length ? items.map(item => `<article class="achievement-card ${item.unlocked ? 'unlocked' : 'locked'} ${item.selected ? 'selected' : ''}"><div class="achievement-icon">${item.iconUrl ? imageWithFallback(item.iconUrl, '', '\u2605') : '&#9733;'}</div><h3>${escapeHtml(item.displayName)}</h3><p>${escapeHtml(item.description)}</p><button class="primary" data-feature-achievement="${escapeHtml(item.id)}" type="button" ${item.unlocked ? '' : 'disabled'}>${item.selected ? 'Featured' : item.unlocked ? 'Feature' : 'Locked'}</button></article>`).join('') : emptyCard('No achievement definitions are configured.');
  }

  function renderTitles(data) {
    const items = data.items || [];
    $('titleList').innerHTML = items.length ? items.map(item => `<article class="title-card ${item.unlocked ? 'unlocked' : 'locked'} ${item.selected ? 'selected' : ''}"><div><h3 style="color:${escapeHtml(item.color || 'inherit')}">${escapeHtml(item.displayName)}</h3><p>${escapeHtml(item.description)}</p></div><button class="primary" data-select-title="${escapeHtml(item.id)}" type="button" ${item.unlocked ? '' : 'disabled'}>${item.selected ? 'Selected' : item.unlocked ? 'Select' : 'Locked'}</button></article>`).join('') : emptyCard('No title definitions are configured.');
  }

  function showPlayerSearch() {
    $('playerSearchView').classList.remove('hidden');
    $('publicProfileView').classList.add('hidden');
    $('pageTitle').textContent = 'PLAYER SEARCH';
  }

  function publicAvatarHtml(profile, compact = false) {
    const username = String(profile.username || '-----');
    const avatar = profile.hasAvatar && profile.avatarUrl
      ? imageWithFallback(profile.avatarUrl, `${username} avatar`, username[0] || '?')
      : `<span>${escapeHtml(username[0] || '?')}</span>`;
    const featured = profile.featuredAchievement;
    const featuredHtml = featured
      ? `<span class="${compact ? 'compact-featured-achievement' : 'profile-card-featured-achievement'}" title="${escapeHtml(featured.displayName || 'Featured achievement')}">${featured.iconUrl ? imageWithFallback(featured.iconUrl, '', '\u2605') : '&#9733;'}</span>`
      : '';
    return `<span class="${compact ? 'compact-profile-avatar-wrap' : 'profile-card-avatar-wrap'}"><span class="${compact ? 'compact-profile-avatar' : 'profile-card-avatar'}">${avatar}</span>${featuredHtml}</span>`;
  }

  async function searchPlayers(event) {
    if (event) event.preventDefault();
    const q = $('playerSearchInput').value.trim().toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 5);
    $('playerSearchInput').value = q;
    if (!q) { $('playerSearchStatus').textContent = 'Enter one to five letters or numbers.'; return; }
    $('playerSearchButton').disabled = true;
    $('playerSearchStatus').textContent = 'Searching players…';
    $('playerSearchResults').innerHTML = emptyCard('Searching…');
    try {
      const data = await api('/api/profiles/search', { query: { q } });
      const results = data.results || [];
      $('playerSearchStatus').textContent = `${results.length} player${results.length === 1 ? '' : 's'} found.`;
      $('playerSearchResults').innerHTML = results.length ? results.map(player => {
        const title = player.selectedTitle ? `<span class="compact-profile-title">${escapeHtml(player.selectedTitle)}</span>` : '';
        return `<button class="profile-search-row" data-public-profile="${escapeHtml(player.username)}" type="button">${publicAvatarHtml(player, true)}<span class="profile-search-identity"><strong>${escapeHtml(player.username)}</strong>${title}<small>${Number(player.totalPlays || 0).toLocaleString()} plays · ${Number(player.achievementsCollected || 0)} / ${Number(player.totalAchievements || 0)} achievements</small></span><span class="profile-search-chevron" aria-hidden="true">›</span></button>`;
      }).join('') : emptyCard(`No public profiles match ${q}.`);
    } catch (error) {
      $('playerSearchStatus').textContent = error.message;
      $('playerSearchResults').innerHTML = emptyCard(error.message);
    } finally { $('playerSearchButton').disabled = false; }
  }

  function renderPublicProfile(profile) {
    const username = String(profile.username || '-----');
    $('publicProfileUsername').textContent = username;
    $('publicProfileAvatarFallback').textContent = username[0] || '?';
    const avatar = $('publicProfileAvatar');
    const fallback = $('publicProfileAvatarFallback');
    if (profile.hasAvatar && profile.avatarUrl) {
      avatar.onload = () => { avatar.classList.remove('hidden'); fallback.classList.add('hidden'); };
      avatar.onerror = () => { avatar.classList.add('hidden'); fallback.classList.remove('hidden'); };
      avatar.src = profile.avatarUrl;
    } else {
      avatar.classList.add('hidden'); avatar.removeAttribute('src'); fallback.classList.remove('hidden');
    }
    const title = profile.selectedTitle || '';
    $('publicProfileSelectedTitle').textContent = title;
    $('publicProfileSelectedTitle').classList.toggle('hidden', !title);
    const featured = profile.featuredAchievement;
    $('publicProfileFeaturedAchievement').classList.toggle('hidden', !featured);
    $('publicProfileFeaturedAchievement').title = featured ? featured.displayName || 'Featured achievement' : '';
    $('publicProfileFeaturedAchievement').innerHTML = featured && featured.iconUrl ? imageWithFallback(featured.iconUrl, '', '\u2605') : '&#9733;';

    const stats = [
      ['Total plays', profile.totalPlays || 0], ['Total clears', profile.totalClears || 0],
      ['Uploaded tracks', profile.uploadCount || 0],
      ['Achievements', `${profile.achievementsCollected || 0} / ${profile.totalAchievements || 0}`]
    ];
    $('publicProfileStats').innerHTML = stats.map(([label, value]) => `<article class="panel"><span>${escapeHtml(label)}</span><strong>${escapeHtml(value)}</strong></article>`).join('');

    const achievements = profile.visibleAchievements || [];
    $('publicProfileAchievements').innerHTML = achievements.length ? achievements.map(item => `<article class="achievement-card unlocked"><div class="achievement-icon">${item.iconUrl ? imageWithFallback(item.iconUrl, '', '\u2605') : '&#9733;'}</div><h3>${escapeHtml(item.displayName)}</h3><p>${escapeHtml(item.description)}</p></article>`).join('') : emptyCard('No visible achievements collected yet.');

    const summary = profile.scoreSummary || {};
    const scoreStats = [
      ['Leaderboard scores', summary.leaderboardScores || 0], ['Tracks scored', summary.tracksWithScores || 0],
      ['Global records held', summary.globalRecordsHeld || 0], ['Best global rank', Number(summary.bestGlobalRank) > 0 ? `#${summary.bestGlobalRank}` : '--']
    ];
    $('publicProfileScoreSummary').innerHTML = scoreStats.map(([label, value]) => `<article class="panel"><span>${escapeHtml(label)}</span><strong>${escapeHtml(value)}</strong></article>`).join('');
    const scores = profile.bestScores || [];
    $('publicProfileBestScores').innerHTML = scores.length ? scores.map(score => `<article><h3>${escapeHtml(score.trackTitle || score.trackId || 'Unknown track')}</h3><div class="card-meta"><span>${escapeHtml((score.difficulty || '').toUpperCase())}</span><strong>${Number(score.score || 0).toLocaleString()} PTS</strong><span>${Number(score.rankPosition) > 0 ? `Rank #${Number(score.rankPosition)}` : 'Unranked'}</span></div></article>`).join('') : emptyCard('No public leaderboard scores yet.');
    const uploads = profile.publicUploads || [];
    $('publicProfileUploads').innerHTML = uploads.length ? uploads.map(track => `<article><h3>${escapeHtml(track.title || 'Untitled track')}</h3><p>${escapeHtml(track.artist || 'Unknown artist')}</p><div class="card-meta"><span>${escapeHtml((track.availableDifficulties || []).join(' / ').toUpperCase())}</span><span>${formatTime(track.duration)}</span><span>${Number(track.plays || 0).toLocaleString()} plays</span><span>${Number(track.likes || 0).toLocaleString()} likes</span></div></article>`).join('') : emptyCard('This player has no public uploaded tracks.');
  }

  async function openPublicProfile(username) {
    const safeUsername = String(username || '').trim().toUpperCase();
    if (!validUsername(safeUsername)) return;
    showPage('players');
    $('playerSearchView').classList.add('hidden');
    $('publicProfileView').classList.remove('hidden');
    $('pageTitle').textContent = 'PUBLIC PROFILE';
    $('publicProfileUsername').textContent = safeUsername;
    $('publicProfileStats').innerHTML = emptyCard('Loading public profile…');
    ['publicProfileAchievements','publicProfileScoreSummary','publicProfileBestScores','publicProfileUploads'].forEach(id => { $(id).innerHTML = ''; });
    try { renderPublicProfile(await api('/api/profile/public', { query: { username: safeUsername } })); }
    catch (error) {
      $('publicProfileStats').innerHTML = emptyCard(error.message);
      $('publicProfileAchievements').innerHTML = '';
    }
  }

  function renderAnimationCatalog() {
    const select = $('skinSelect');
    const skins = app.animationSkins || [];
    select.replaceChildren(...skins.map(skin => {
      const option = document.createElement('option');
      option.value = skin.id;
      const access = skin.isDefault ? ' - DEFAULT / SYSTEM / READ-ONLY' : skin.isReadOnly ? ' - SYSTEM / READ-ONLY' : skin.isPublic ? ' - PUBLIC' : ' - PRIVATE';
      option.textContent = `${skin.displayName || skin.id}${access}`;
      return option;
    }));
    if (skins.some(skin => skin.id === app.selectedSkinId)) select.value = app.selectedSkinId;
    select.disabled = skins.length === 0;
    $('selectSkinButton').disabled = skins.length === 0 || !app.isRegistered;
    const selected = skinById(app.selectedSkinId);
    $('selectedAnimationInfo').textContent = selected
      ? `${selected.displayName || selected.id} - ${selected.author || 'Unknown author'} - ${(selected.states || []).map(state => state.id).join(', ') || 'no states'}${selected.isReadOnly ? ' - System read-only' : ''}`
      : 'No PNG/catalog animation is available. The companion preview stays hidden.';
    $('animationSkinList').innerHTML = skins.length ? skins.map(skin => `<article class="animation-state-card"><strong>${escapeHtml(skin.displayName || skin.id)}</strong><small>${skin.isDefault ? 'System / Default / Read-only<br>' : skin.isReadOnly ? 'System / Read-only<br>' : 'User-owned custom skin<br>'}${escapeHtml((skin.states || []).map(state => `${state.id}: ${state.frameCount} frame${state.frameCount === 1 ? '' : 's'}`).join(' / ') || 'No states')}</small></article>`).join('') : emptyCard('No animation skins are available.');
  }

  async function submitAvatar(event) {
    event.preventDefault();
    const file = $('avatarInput').files[0];
    if (!file) { $('avatarStatus').textContent = 'Choose a PNG or JPEG image.'; return; }
    const form = new FormData();
    form.append('deviceId', app.deviceId);
    form.append('username', app.username);
    form.append('avatar', file, file.name);
    $('avatarButton').disabled = true;
    $('avatarStatus').textContent = 'Uploading and resizing avatar…';
    try {
      const response = await fetch(query('/api/profile/avatar'), { method: 'POST', body: form, cache: 'no-store' });
      const data = await response.json().catch(() => ({ error: 'Invalid avatar response.' }));
      if (!response.ok) throw new Error(data.error || `Avatar upload failed (${response.status}).`);
      app.profile = data;
      setProfileAvatar(data.avatarUrl || '');
      $('avatarStatus').textContent = 'Avatar saved.';
    } catch (error) { $('avatarStatus').textContent = error.message; }
    finally { $('avatarButton').disabled = false; }
  }

  async function selectSkin() {
    const skinId = $('skinSelect').value;
    if (!skinId) return;
    $('selectSkinButton').disabled = true;
    try {
      app.profile = await api('/api/profile/skin/select', { method: 'POST', body: { username: app.username, skinId } });
      app.selectedSkinId = app.profile.selectedSkinId || skinId;
      await loadDogAnimations();
      $('selectedAnimationInfo').textContent = `Selected ${skinById(app.selectedSkinId)?.displayName || app.selectedSkinId}.`;
    } catch (error) { $('selectedAnimationInfo').textContent = error.message; }
    finally { $('selectSkinButton').disabled = false; }
  }

  async function submitAnimationState(event) {
    event.preventDefault();
    const files = Array.from($('customFrames').files || []);
    const stateId = String($('customStatePreset').value || '').trim().toLowerCase().replace(/[^a-z0-9_-]/g, '');
    if (!stateId || !app.animationStates.some(state => state.id === stateId) || !files.length) { $('animationUploadStatus').textContent = 'Choose one of the listed animations and one or more PNG frames.'; return; }
    if (files.some(file => !file.name.toLowerCase().endsWith('.png'))) { $('animationUploadStatus').textContent = 'Every frame must be a PNG.'; return; }
    const form = new FormData();
    form.append('deviceId', app.deviceId);
    form.append('username', app.username);
    form.append('skinId', $('customSkinId').value.trim());
    form.append('displayName', $('customSkinName').value.trim());
    form.append('stateId', stateId);
    form.append('fps', $('customAnimationFps').value);
    files.forEach(file => form.append('frames', file, file.name));
    $('animationUploadButton').disabled = true;
    $('animationUploadStatus').textContent = `Uploading ${files.length} frame${files.length === 1 ? '' : 's'}…`;
    try {
      const response = await fetch(query('/api/profile/skin/upload-state'), { method: 'POST', body: form, cache: 'no-store' });
      const data = await response.json().catch(() => ({ error: 'Invalid animation upload response.' }));
      if (!response.ok) throw new Error(data.error || `Animation upload failed (${response.status}).`);
      $('animationUploadStatus').textContent = 'Animation state saved. Select its skin above to use it.';
      await loadProfile();
      await loadAnimationStates();
      await loadDogAnimations();
    } catch (error) { $('animationUploadStatus').textContent = error.message; }
    finally { $('animationUploadButton').disabled = false; }
  }

  async function loadCapabilities() {
    try {
      const capabilities = await api('/api/capabilities');
      app.youtubeEnabled = Boolean(capabilities.youtubeImport);
      $('youtubeCapability').textContent = app.youtubeEnabled
        ? 'YouTube import is available on this arcade.'
        : 'YouTube import is disabled by the arcade operator.';
      document.querySelector('.youtube-placeholder').classList.toggle('enabled', app.youtubeEnabled);
      ['youtubeInput','youtubeTitle','youtubeArtist','youtubeDifficulty','youtubeButton'].forEach(id => { $(id).disabled = !app.youtubeEnabled; });
    } catch (error) {
      app.youtubeEnabled = false;
      $('youtubeCapability').textContent = `Could not read server capabilities: ${error.message}`;
    }
  }
  function setGenerationControlsDisabled(disabled) {
    $('uploadButton').disabled = disabled;
    $('mp3Input').disabled = disabled;
    $('uploadSourceUrl').disabled = disabled;
    ['youtubeInput','youtubeTitle','youtubeArtist','youtubeDifficulty','youtubeButton'].forEach(id => {
      $(id).disabled = disabled || !app.youtubeEnabled;
    });
  }
  function setUploadStatus(status, progress, message, error = '') {
    const panel = $('uploadProgress');
    panel.classList.remove('hidden', 'failed', 'done');
    panel.classList.toggle('failed', status === 'failed');
    panel.classList.toggle('done', status === 'done');
    $('uploadProgressFill').style.width = `${Math.max(0, Math.min(100, Number(progress || 0) * 100))}%`;
    $('uploadStatus').textContent = message || status;
    $('uploadError').textContent = error || '';
  }
  async function pollUploadJob(jobId) {
    for (;;) {
      await new Promise(resolve => setTimeout(resolve, 700));
      const job = await api('/api/upload-status', { query: { jobId } });
      setUploadStatus(job.status, job.progress, job.message, job.error);
      if (job.status === 'done') {
        setGenerationControlsDisabled(false);
        setUploadStatus('done', 1, 'Track generated. It is now available in USER TRACKS.');
        await loadTracks();
        await renderUploads();
        return;
      }
      if (job.status === 'failed') throw new Error(job.error || job.message || 'Chart generation failed.');
    }
  }
  async function submitUpload(event) {
    event.preventDefault();
    const file = $('mp3Input').files[0];
    if (!file) { setUploadStatus('failed', 0, 'Select an MP3 file.', 'No file selected.'); return; }
    if (!file.name.toLowerCase().endsWith('.mp3')) { setUploadStatus('failed', 0, 'Only MP3 files are accepted.', 'Choose a file ending in .mp3.'); return; }
    const form = new FormData();
    form.append('deviceId', app.deviceId);
    form.append('username', app.username);
    form.append('difficulty', $('uploadDifficulty').value);
    form.append('title', $('uploadTitle').value.trim());
    form.append('artist', $('uploadArtist').value.trim());
    form.append('sourceUrl', $('uploadSourceUrl').value.trim());
    form.append('file', file, file.name);
    setGenerationControlsDisabled(true);
    setUploadStatus('uploading', .01, 'Uploading MP3 to the arcade…');
    try {
      const response = await fetch(query('/api/upload'), { method: 'POST', body: form, cache: 'no-store' });
      const data = await response.json().catch(() => ({ error: 'Invalid upload response.' }));
      if (!response.ok || !data.ok) throw new Error(data.error || `Upload failed (${response.status}).`);
      setUploadStatus('queued', .02, 'Upload complete. Waiting for analysis…');
      await pollUploadJob(data.jobId);
    } catch (error) {
      setGenerationControlsDisabled(false);
      setUploadStatus('failed', 1, 'Upload or generation failed.', error.message);
    }
  }
  async function submitYouTubeImport() {
    if (!app.youtubeEnabled) return;
    const url = $('youtubeInput').value.trim();
    if (!url) { setUploadStatus('failed', 0, 'Enter a YouTube URL.', 'The URL field is empty.'); return; }
    setGenerationControlsDisabled(true);
    setUploadStatus('queued', .01, 'Sending YouTube import request…');
    try {
      const data = await api('/api/upload-youtube', {
        method: 'POST',
        body: {
          username: app.username,
          url,
          difficulty: $('youtubeDifficulty').value,
          title: $('youtubeTitle').value.trim(),
          artist: $('youtubeArtist').value.trim()
        }
      });
      if (!data.ok) throw new Error(data.error || 'YouTube import was rejected.');
      setUploadStatus('downloading', .02, 'Starting YouTube audio download…');
      await pollUploadJob(data.jobId);
    } catch (error) {
      setGenerationControlsDisabled(false);
      setUploadStatus('failed', 1, 'YouTube import failed.', error.message);
    }
  }
  async function loadTracks() {
    try {
      const data = await api('/api/tracks'); app.tracks = data.tracks || [];
      const select = $('trackSelect');
      select.replaceChildren(...app.tracks.map(track => {
        const option = document.createElement('option');
        option.value = track.id;
        option.textContent = track.title;
        return option;
      }));
      if (app.state && app.state.trackId && app.tracks.some(track => track.id === app.state.trackId)) select.value = app.state.trackId;
    } catch (_) { app.tracks = []; $('trackSelect').innerHTML = '<option>No tracks available</option>'; }
  }
  async function renderLeaderboard() {
    if (!app.tracks.length) await loadTracks();
    const trackId = $('trackSelect').value || (app.state && app.state.trackId) || '';
    const target = $('leaderboardList');
    if (!trackId) { target.innerHTML = emptyCard('No track selected.'); return; }
    const track = app.tracks.find(item => item.id === trackId);
    const available = track && Array.isArray(track.availableDifficulties) ? track.availableDifficulties.map(value => String(value).toLowerCase()) : [];
    if (available.length && !available.includes(app.difficulty)) {
      app.difficulty = available[0];
      document.querySelectorAll('.difficulty-buttons button').forEach(button =>
        button.classList.toggle('active', button.dataset.difficulty === app.difficulty));
    }
    target.innerHTML = emptyCard('Loading leaderboard…');
    try {
      const data = await api('/api/leaderboard', { query: { trackId, difficulty: app.difficulty, view: app.leaderboardView } });
      renderLeaderboardRows(target, data.entries || [], 'No scores yet.');
    } catch (error) { target.innerHTML = emptyCard(error.message); }
  }

  function formatWeeklyRemaining(totalSeconds) {
    const seconds = Math.max(0, Math.floor(Number(totalSeconds) || 0));
    const days = Math.floor(seconds / 86400);
    const hours = Math.floor(seconds % 86400 / 3600);
    const minutes = Math.floor(seconds % 3600 / 60);
    const secs = seconds % 60;
    return days > 0 ? `${days}d ${hours}h ${minutes}m` : `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
  }
  function updateWeeklyCountdown() {
    if (!$('weeklyTimeRemaining')) return;
    const remaining = app.weeklyEndsAt ? (app.weeklyEndsAt - Date.now()) / 1000 : 0;
    $('weeklyTimeRemaining').textContent = app.weeklyEndsAt ? formatWeeklyRemaining(remaining) : '—';
  }
  function renderWeeklyChallenge(data) {
    const challenge = data.challenge || {};
    $('weeklyTitle').textContent = challenge.title || 'No weekly challenge';
    $('weeklyArtist').textContent = challenge.artist || 'Unknown artist';
    $('weeklyDifficulty').textContent = String(challenge.difficulty || '—').toUpperCase();
    app.weeklyEndsAt = challenge.endUtc ? new Date(challenge.endUtc).getTime() : 0;
    updateWeeklyCountdown();
    $('weeklyLikes').textContent = Number(data.likesTotal || 0).toLocaleString();
    $('weeklyPlays').textContent = Number(data.totalTimesPlayed || 0).toLocaleString();
    $('weeklyBest').textContent = Number(data.weeklyBest) > 0 ? Number(data.weeklyBest).toLocaleString() : '—';
    $('weeklyRank').textContent = Number(data.weeklyRank) > 0 ? `#${Number(data.weeklyRank)}` : '—';
    $('weeklySourceType').textContent = challenge.sourceType || '—';
    const start = challenge.startUtc ? new Date(challenge.startUtc).toLocaleString() : '—';
    const end = challenge.endUtc ? new Date(challenge.endUtc).toLocaleString() : '—';
    $('weeklyWindow').textContent = `${start} – ${end}`;
    const source = safeHttpUrl(challenge.sourceUrl);
    $('weeklySourceLink').classList.toggle('hidden', !source);
    if (source) $('weeklySourceLink').href = source;
    else $('weeklySourceLink').removeAttribute('href');
    $('weeklySelectButton').disabled = !data.canSelectOnArcade;
    $('weeklyStatus').textContent = data.status || '';
  }
  async function loadWeeklyChallenge() {
    $('weeklyStatus').textContent = 'Loading weekly challenge…';
    try { renderWeeklyChallenge(await api('/api/weekly')); }
    catch (error) {
      app.weeklyEndsAt = 0;
      $('weeklyTitle').textContent = 'Weekly challenge unavailable';
      $('weeklyTimeRemaining').textContent = '—';
      $('weeklyStatus').textContent = error.message;
      $('weeklySelectButton').disabled = true;
    }
  }
  function renderWeeklyRows(rows) {
    const target = $('weeklyLeaderboardList');
    target.innerHTML = rows.length ? rows.map(row => {
      const profile = row.profile || {};
      const username = String(profile.username || '-----').toUpperCase();
      const tag = profile.hasPublicProfile ? 'button' : 'div';
      const action = profile.hasPublicProfile ? ` data-public-profile="${escapeHtml(username)}" type="button" aria-label="Open ${escapeHtml(username)} public profile"` : '';
      const title = profile.selectedTitle ? `<span class="compact-profile-title">${escapeHtml(profile.selectedTitle)}</span>` : '';
      const timestamp = row.timestampUtc ? new Date(row.timestampUtc).toLocaleString() : 'Unknown time';
      return `<${tag} class="weekly-rank-row ${username === app.username ? 'me' : ''}"${action}><strong class="weekly-rank-number">#${Number(row.rank || 0)}</strong>${publicAvatarHtml(profile, true)}<span class="weekly-player-identity"><strong>${escapeHtml(username)}</strong>${title}</span><span class="weekly-score-block"><strong>${Number(row.score || 0).toLocaleString()} PTS</strong><small>${escapeHtml(timestamp)}</small></span></${tag}>`;
    }).join('') : emptyCard('No valid leaderboard scores have been set during this challenge yet.');
  }
  async function loadWeeklyLeaderboard() {
    $('weeklyLeaderboardList').innerHTML = emptyCard('Loading weekly leaderboard…');
    try {
      const data = await api('/api/weekly/leaderboard', { query: { mode: app.weeklyMode } });
      renderWeeklyRows(data.rows || []);
    } catch (error) { $('weeklyLeaderboardList').innerHTML = emptyCard(error.message); }
  }

  function clearAdminSession() {
    app.adminToken = '';
    sessionStorage.removeItem(adminTokenStorage);
    if ($('adminShell')) $('adminShell').classList.add('hidden');
    if ($('adminLoginForm')) $('adminLoginForm').classList.remove('hidden');
    if ($('adminPasswordInput')) $('adminPasswordInput').value = '';
  }

  function showAdminShell() {
    $('adminLoginForm').classList.add('hidden');
    $('adminShell').classList.remove('hidden');
  }

  async function openAdmin() {
    if (String(app.username || '').toUpperCase() !== 'MICHE') return;
    if (!app.adminToken) { clearAdminSession(); setTimeout(() => $('adminPasswordInput').focus(), 0); return; }
    try {
      await api('/api/admin/status');
      showAdminShell();
      await loadAdminTab(app.adminTab);
    } catch (error) {
      clearAdminSession();
      $('adminLoginStatus').textContent = error.message;
    }
  }

  function adminDate(value) {
    if (!value) return '—';
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? escapeHtml(value) : date.toLocaleString();
  }

  function adminAvatar(user, large = false) {
    const name = String(user.username || '-----').toUpperCase();
    const image = user.hasAvatar && user.avatarUrl ? imageWithFallback(user.avatarUrl, `${name} avatar`, name[0] || '?') : escapeHtml(name[0] || '?');
    return `<span class="admin-avatar ${large ? 'large' : ''}">${image}</span>`;
  }

  function adminButtons(buttons) {
    return `<div class="admin-actions">${buttons.filter(Boolean).join('')}</div>`;
  }

  function actionButton(label, action, data = '', danger = false) {
    return `<button class="${danger ? 'danger' : 'secondary'} compact-action" type="button" data-admin-action="${action}" ${data}>${escapeHtml(label)}</button>`;
  }

  function metricGrid(items) {
    return `<div class="admin-metric-grid">${items.map(([label, value]) => `<article><span>${escapeHtml(label)}</span><strong>${escapeHtml(String(value ?? '—'))}</strong></article>`).join('')}</div>`;
  }

  function adminUserCard(user) {
    const username = escapeHtml(user.username);
    return `<article class="panel admin-person-card">
      <div class="admin-person-heading">${adminAvatar(user)}<div><h3>${username}</h3><p>${escapeHtml(user.selectedTitle || 'No selected title')}</p></div><span class="admin-presence ${user.hasAvatar ? 'ok' : ''}">${user.hasAvatar ? 'Avatar' : 'No avatar'}</span></div>
      ${metricGrid([['Uploads', user.uploadCount], ['Runs', user.runAttemptCount], ['Scores', user.scoreAttemptCount], ['Achievements', `${user.achievementsCollected}/${user.totalAchievements}`], ['Plays', user.totalPlays], ['Clears / Fails', `${user.totalClears} / ${user.totalFails}`]])}
      <dl class="details"><div><dt>FEATURED</dt><dd>${escapeHtml(user.featuredAchievement || 'None')}</dd></div><div><dt>ANIMATION SKIN</dt><dd>${escapeHtml(user.selectedSkin || 'None')}</dd></div><div><dt>LAST SEEN</dt><dd>${adminDate(user.lastSeen)}</dd></div></dl>
      ${adminButtons([
        actionButton('Admin User Details', 'open-user', `data-username="${username}"`),
        actionButton('Manage unlocks', 'open-user-unlocks', `data-username="${username}"`),
        actionButton('Public profile', 'public-profile', `data-username="${username}"`),
        actionButton('Clear title', 'clear-title', `data-username="${username}"`),
        actionButton('Clear featured', 'clear-featured', `data-username="${username}"`),
        actionButton('Clear skin', 'clear-skin', `data-username="${username}"`),
        actionButton('Reset avatar', 'reset-avatar', `data-username="${username}"`, true)
      ])}</article>`;
  }

  async function loadAdminTab(tab) {
    app.adminTab = tab;
    app.adminUsername = '';
    $('adminMainView').classList.remove('hidden');
    $('adminUserView').classList.add('hidden');
    document.querySelectorAll('[data-admin-tab]').forEach(button => button.classList.toggle('active', button.dataset.adminTab === tab));
    $('adminToolbar').innerHTML = '';
    $('adminStatus').textContent = 'Loading admin data…';
    $('adminContent').innerHTML = emptyCard('Loading…');
    try {
      if (tab === 'people') await renderAdminPeople();
      else if (tab === 'uploads') await renderAdminUploads();
      else if (tab === 'tracks') await renderAdminTracks();
      else if (tab === 'animations') await renderAdminAnimations();
      else if (tab === 'avatars') await renderAdminAvatars();
      else if (tab === 'weekly') await renderAdminWeekly();
      else if (tab === 'definitions') await renderAdminDefinitions();
      else await renderAdminNotifications();
      $('adminStatus').textContent = '';
    } catch (error) {
      $('adminStatus').textContent = error.message;
      $('adminContent').innerHTML = emptyCard(error.message);
    }
  }

  async function renderAdminPeople() {
    const data = await api('/api/admin/users');
    const users = data.users || [];
    $('adminToolbar').innerHTML = `<span class="eyebrow">${users.length} REGISTERED PROFILE${users.length === 1 ? '' : 'S'}</span>`;
    $('adminContent').innerHTML = users.length ? `<div class="admin-card-list">${users.map(adminUserCard).join('')}</div>` : emptyCard('No registered users.');
  }

  function uploadCard(upload, includeOwner) {
    const id = escapeHtml(upload.id);
    const owner = includeOwner ? `<div><dt>UPLOADER</dt><dd>${escapeHtml(upload.uploaderUsername || 'Unknown')}</dd></div>` : '';
    const sourceUrl = /^https?:\/\//i.test(upload.sourceUrl || '') ? `<a class="text-link" href="${escapeHtml(upload.sourceUrl)}" target="_blank" rel="noopener noreferrer">Open source</a>` : '—';
    return `<article class="panel admin-data-card"><div class="admin-card-title"><div><h3>${escapeHtml(upload.title || id)}</h3><p>${escapeHtml(upload.artist || 'Unknown artist')}</p></div><span class="admin-presence ${upload.filesAvailable ? 'ok' : 'bad'}">${upload.filesAvailable ? 'Files ready' : 'Files missing'}</span></div>
      <dl class="details">${owner}<div><dt>TRACK ID</dt><dd>${id}</dd></div><div><dt>SOURCE TYPE</dt><dd>${escapeHtml(upload.sourceType || '—')}</dd></div><div><dt>SOURCE URL</dt><dd>${sourceUrl}</dd></div><div><dt>DIFFICULTIES</dt><dd>${escapeHtml((upload.availableDifficulties || []).join(', ') || '—')}</dd></div><div><dt>UPLOADED</dt><dd>${adminDate(upload.uploadDate)}</dd></div><div><dt>PLAYS / LIKES</dt><dd>${Number(upload.plays || 0)} / ${Number(upload.likes || 0)}</dd></div><div><dt>GENERATION</dt><dd>${escapeHtml(upload.generationStatus || 'unknown')}</dd></div><div><dt>ERROR</dt><dd>${escapeHtml(upload.generationError || '—')}</dd></div></dl>
      ${adminButtons([actionButton('Open track info', 'track-info', `data-track-id="${id}"`), actionButton('Select on Arcade', 'select-track', `data-track-id="${id}" data-difficulty="${escapeHtml((upload.availableDifficulties || [])[0] || '')}"`), actionButton('Delete upload', 'delete-upload', `data-track-id="${id}"`, true)])}</article>`;
  }

  async function renderAdminUploads() {
    const data = await api('/api/admin/uploads');
    $('adminToolbar').innerHTML = actionButton('Rescan user tracks', 'rescan-tracks');
    $('adminContent').innerHTML = (data.uploads || []).length ? `<div class="admin-card-list">${data.uploads.map(x => uploadCard(x, true)).join('')}</div>` : emptyCard('No user uploads found.');
  }

  function trackCard(track) {
    const id = escapeHtml(track.id);
    const sourceUrl = /^https?:\/\//i.test(track.sourceUrl || '') ? `<a class="text-link" href="${escapeHtml(track.sourceUrl)}" target="_blank" rel="noopener noreferrer">Open source</a>` : '—';
    return `<article class="panel admin-data-card"><div class="admin-card-title"><div><h3>${escapeHtml(track.title)}</h3><p>${escapeHtml(track.artist || 'Unknown artist')}</p></div><span class="admin-presence ${track.filesAvailable ? 'ok' : 'bad'}">${track.isUserTrack ? 'User upload' : 'Built-in'}</span></div>
      <dl class="details"><div><dt>TRACK ID</dt><dd>${id}</dd></div><div><dt>SOURCE TYPE</dt><dd>${escapeHtml(track.sourceType || '—')}</dd></div><div><dt>DIFFICULTIES</dt><dd>${escapeHtml((track.availableDifficulties || []).join(', ') || '—')}</dd></div><div><dt>LIKES / PLAYS</dt><dd>${Number(track.likes || 0)} / ${Number(track.plays || 0)}</dd></div><div><dt>DOWNLOAD</dt><dd>${track.downloadAllowed ? 'Allowed' : 'Not allowed'}</dd></div><div><dt>FILES</dt><dd>${track.filesAvailable ? 'Available' : 'Missing'}</dd></div><div><dt>SOURCE URL</dt><dd>${sourceUrl}</dd></div></dl>
      ${adminButtons([actionButton('Open track info', 'track-info', `data-track-id="${id}"`), actionButton('Select on Arcade', 'select-track', `data-track-id="${id}" data-difficulty="${escapeHtml((track.availableDifficulties || [])[0] || '')}"`), actionButton('Set weekly challenge', 'weekly-from-track', `data-track-id="${id}" data-difficulty="${escapeHtml((track.availableDifficulties || [])[0] || '')}"`)])}</article>`;
  }

  async function renderAdminTracks() {
    const data = await api('/api/admin/tracks');
    $('adminToolbar').innerHTML = actionButton('Refresh track catalog', 'rescan-tracks');
    $('adminContent').innerHTML = (data.tracks || []).length ? `<div class="admin-card-list">${data.tracks.map(trackCard).join('')}</div>` : emptyCard('No tracks found.');
  }

  function animationCard(skin, userView = false) {
    const skinId = escapeHtml(skin.skinId);
    const owner = escapeHtml(skin.ownerUsername || (skin.isPublic ? 'Built-in' : 'Unknown'));
    const readOnly = Boolean(skin.isReadOnly || skin.isPublic);
    const states = (skin.states || []).map(state => `<li><strong>${escapeHtml(state.label)}</strong><span>${Number(state.frameCount || 0)} frames</span>${!readOnly ? actionButton('Delete state', 'delete-animation-state', `data-username="${escapeHtml(skin.ownerUsername)}" data-skin-id="${skinId}" data-state="${escapeHtml(state.state)}"`, true) : ''}</li>`).join('');
    const select = userView ? actionButton(skin.selected ? 'Selected' : 'Select skin', 'select-skin', `data-username="${escapeHtml(app.adminUsername)}" data-skin-id="${skinId}"`) : '';
    const access = skin.isDefault ? 'System / Default / Read-only' : readOnly ? 'System / Read-only' : 'User custom';
    return `<article class="panel admin-data-card"><div class="admin-card-title"><div><h3>${escapeHtml(skin.displayName)}</h3><p>${owner}</p></div><span class="admin-presence ${readOnly ? 'ok' : ''}">${access}</span></div><dl class="details"><div><dt>SKIN ID</dt><dd>${skinId}</dd></div><div><dt>FPS</dt><dd>${Number(skin.fps || 0)}</dd></div><div><dt>ACCESS</dt><dd>${access}</dd></div><div><dt>SELECTED</dt><dd>${skin.selected ? 'Yes' : 'No'}</dd></div></dl><ul class="admin-state-list">${states || '<li>No valid states</li>'}</ul>${adminButtons([select])}</article>`;
  }

  async function renderAdminAnimations() {
    const data = await api('/api/admin/animations');
    $('adminToolbar').innerHTML = `<button class="secondary compact-action" type="button" data-admin-action="rescan-animations" title="Scans the companion animation folders again and refreshes the list of available skins, states, and PNG frames. Use this after manually adding, removing, or fixing animation files.">Rescan Animation Files</button>`;
    $('adminContent').innerHTML = (data.skins || []).length ? `<div class="admin-card-list">${data.skins.map(x => animationCard(x)).join('')}</div>` : emptyCard('No animation skins found.');
  }

  async function renderAdminAvatars() {
    const data = await api('/api/admin/avatars');
    $('adminContent').innerHTML = (data.users || []).length ? `<div class="admin-avatar-grid">${data.users.map(user => `<article class="panel">${adminAvatar(user, true)}<h3>${escapeHtml(user.username)}</h3><p class="muted">Upload date unavailable · last seen ${adminDate(user.lastSeen)}</p>${actionButton('Reset avatar', 'reset-avatar', `data-username="${escapeHtml(user.username)}"`, true)}</article>`).join('')}</div>` : emptyCard('No users have avatars.');
  }

  async function renderAdminWeekly() {
    const data = await api('/api/admin/weekly');
    const now = new Date();
    const end = new Date(now.getTime() + 7 * 86400000);
    const localValue = date => new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
    const trackOptions = (data.tracks || []).map(track => `<option value="${escapeHtml(track.id)}" data-difficulties="${escapeHtml((track.availableDifficulties || []).join(','))}">${escapeHtml(track.title)} · ${escapeHtml(track.artist || 'Unknown')}</option>`).join('');
    const current = data.current;
    const currentCard = current ? `<article class="panel"><span class="eyebrow">CURRENT CHALLENGE</span><h2>${escapeHtml(current.title)}</h2><p>${escapeHtml(current.artist)} · ${escapeHtml(current.difficulty)}</p><p class="muted">${adminDate(current.startUtc)} — ${adminDate(current.endUtc)}</p>${adminButtons([actionButton('Select on Arcade', 'select-track', `data-track-id="${escapeHtml(current.trackId)}" data-difficulty="${escapeHtml(current.difficulty)}"`), actionButton('Archive challenge', 'archive-weekly', '', true)])}</article>` : emptyCard('No current challenge.');
    const leaderboard = (data.leaderboard || []).map(row => `<tr><td>#${Number(row.rank || 0)}</td><td>${escapeHtml(row.profile?.username || '-----')}</td><td>${Number(row.score || 0).toLocaleString()}</td><td>${adminDate(row.timestampUtc)}</td></tr>`).join('');
    $('adminContent').innerHTML = `${currentCard}<form id="adminWeeklyForm" class="panel admin-weekly-form"><span class="eyebrow">CREATE OR REPLACE</span><label class="field-label" for="adminWeeklyTrack">TRACK</label><select id="adminWeeklyTrack" required>${trackOptions}</select><label class="field-label" for="adminWeeklyDifficulty">DIFFICULTY</label><select id="adminWeeklyDifficulty"><option value="easy">Easy</option><option value="medium">Medium</option><option value="hard">Hard</option></select><label class="field-label" for="adminWeeklyStart">START</label><input id="adminWeeklyStart" type="datetime-local" value="${localValue(now)}" required><label class="field-label" for="adminWeeklyEnd">END</label><input id="adminWeeklyEnd" type="datetime-local" value="${localValue(end)}" required><button class="primary" type="submit">Set Weekly Challenge</button></form><section class="panel"><h2>Current Weekly Leaderboard</h2><div class="admin-table-wrap"><table class="admin-table"><thead><tr><th>Rank</th><th>User</th><th>Score</th><th>Time</th></tr></thead><tbody>${leaderboard || '<tr><td colspan="4">No scores yet.</td></tr>'}</tbody></table></div></section>`;
    updateAdminWeeklyDifficulty();
  }

  async function renderAdminNotifications() {
    const data = await api('/api/admin/notifications');
    const recent = (data.announcements || []).map(item => `<article class="panel admin-data-card"><span class="eyebrow">ANNOUNCEMENT</span><h3>${escapeHtml(item.title)}</h3><p>${escapeHtml(item.message)}</p><small>${adminDate(item.createdUtc)} · ${escapeHtml(item.actionType || 'none')}${item.actionTarget ? ` · ${escapeHtml(item.actionTarget)}` : ''}</small>${adminButtons([actionButton('Delete announcement', 'delete-announcement', `data-source-id="${escapeHtml(item.sourceId)}"`, true)])}</article>`).join('');
    $('adminContent').innerHTML = `<form id="adminNotificationForm" class="panel admin-notification-form"><span class="eyebrow">BROADCAST TO PLAYERS</span><label class="field-label" for="adminNotificationTitle">TITLE</label><input id="adminNotificationTitle" type="text" maxlength="80" required><label class="field-label" for="adminNotificationMessage">MESSAGE</label><textarea id="adminNotificationMessage" maxlength="500" rows="5" required></textarea><label class="field-label" for="adminNotificationActionType">ACTION</label><select id="adminNotificationActionType"><option value="none">None</option><option value="weekly">Weekly challenge</option><option value="track">Track</option><option value="profile">Profile</option><option value="url">URL</option></select><label class="field-label" for="adminNotificationActionTarget">ACTION TARGET (OPTIONAL)</label><input id="adminNotificationActionTarget" type="text" maxlength="500"><div id="adminNotificationPreview" class="admin-notification-preview"><span class="eyebrow">PREVIEW</span><h3>Announcement title</h3><p>Announcement message</p></div><button class="primary" type="submit">Send announcement</button></form><section><h2>Recent announcements</h2><div class="admin-card-list">${recent || emptyCard('No announcements sent yet.')}</div></section>`;
    updateAdminNotificationPreview();
  }
  function updateAdminNotificationPreview() {
    if (!$('adminNotificationPreview')) return;
    const title = $('adminNotificationTitle')?.value.trim() || 'Announcement title';
    const message = $('adminNotificationMessage')?.value.trim() || 'Announcement message';
    $('adminNotificationPreview').querySelector('h3').textContent = title;
    $('adminNotificationPreview').querySelector('p').textContent = message;
  }

  function definitionCard(item, manageUsername = '') {
    const requirements = (item.requirements || []).map(req => {
      const resultClass = item.evaluated ? (req.passed ? 'pass' : 'fail') : '';
      const resultText = item.evaluated ? req.summary : `${req.metric} ${req.comparison} ${req.expectedValue}`;
      return `<li class="${resultClass}"><strong>${escapeHtml(req.conditionType)} · ${escapeHtml(req.metric)}</strong><span>${escapeHtml(resultText)}</span><small>Aggregation: ${escapeHtml(req.aggregation || 'n/a')} · Filters: track ${escapeHtml(req.trackId || 'any')}, difficulty ${escapeHtml(req.difficulty || 'any')}, end ${escapeHtml(req.endReason || 'any')}, progress ${Number(req.minProgress || 0).toFixed(2)}–${Number(req.maxProgress || 0).toFixed(2)}, weekly ${req.weeklyOnly ? 'only' : 'no'}</small></li>`;
    }).join('');
    const kind = String(item.kind || '').toLowerCase() === 'title' ? 'title' : 'achievement';
    const validDefinition = Boolean(String(item.id || '').trim());
    const management = manageUsername && validDefinition ? adminButtons([
      item.unlocked
        ? actionButton(`Revoke ${kind}`, `revoke-${kind}`, `data-username="${escapeHtml(manageUsername)}" data-definition-id="${escapeHtml(item.id)}"`, true)
        : actionButton(`Grant ${kind}`, `grant-${kind}`, `data-username="${escapeHtml(manageUsername)}" data-definition-id="${escapeHtml(item.id)}"`)
    ]) : '';
    const stateText = !validDefinition ? 'Invalid: missing ID' : item.evaluated ? (item.unlocked ? 'Unlocked' : 'Locked') : (item.iconAssigned ? 'Icon' : 'No icon');
    const stateClass = !validDefinition ? 'bad' : item.evaluated && item.unlocked ? 'ok' : !item.iconAssigned ? 'bad' : '';
    return `<details class="panel admin-definition"><summary><span>${escapeHtml(item.kind)} · ${escapeHtml(item.displayName || item.id)}</span><span class="admin-presence ${stateClass}">${stateText}</span></summary><p>${escapeHtml(item.description || 'No description')}</p><dl class="details"><div><dt>ID</dt><dd>${escapeHtml(item.id)}</dd></div><div><dt>HIDDEN UNTIL UNLOCKED</dt><dd>${item.hiddenUntilUnlocked ? 'Yes' : 'No'}</dd></div><div><dt>SORT ORDER</dt><dd>${Number(item.sortOrder || 0)}</dd></div><div><dt>MATCH MODE</dt><dd>${escapeHtml(item.matchMode)}</dd></div></dl><ul class="admin-condition-list">${requirements || '<li>No requirements.</li>'}</ul>${management}</details>`;
  }

  async function renderAdminDefinitions() {
    const data = await api('/api/admin/definitions');
    $('adminToolbar').innerHTML = `${actionButton('Recalculate unlocks for all users', 'recalculate-all')}${actionButton('Clear invalid selections', 'clear-invalid')}<span class="muted">Assign definitions from People → Manage unlocks.</span>`;
    const all = [...(data.titles || []), ...(data.achievements || [])];
    $('adminContent').innerHTML = all.length ? `<div class="admin-definition-list">${all.map(item => definitionCard(item)).join('')}</div>` : emptyCard('No title or achievement definitions are loaded.');
  }

  async function openAdminUser(username, tab = 'overview') {
    app.adminUsername = String(username || '').toUpperCase();
    app.adminUserTab = tab;
    $('adminMainView').classList.add('hidden');
    $('adminUserView').classList.remove('hidden');
    $('adminUserStatus').textContent = 'Loading user details…';
    try {
      const data = await api('/api/admin/user', { query: { username: app.adminUsername } });
      const user = data.user;
      $('adminUserHeader').innerHTML = `<div class="admin-user-header">${adminAvatar(user)}<div><span class="eyebrow">ADMIN-ONLY USER DETAILS</span><h2>${escapeHtml(user.username)}</h2><p>${escapeHtml(user.selectedTitle || 'No title')} · ${escapeHtml(user.featuredAchievement || 'No featured achievement')}</p><small>Device/profile ID: ${escapeHtml(user.deviceId)}</small></div></div>`;
      if (await loadAdminUserTab(tab, user)) $('adminUserStatus').textContent = '';
    } catch (error) { $('adminUserStatus').textContent = error.message; }
  }

  async function loadAdminUserTab(tab, knownUser) {
    app.adminUserTab = tab;
    document.querySelectorAll('[data-admin-user-tab]').forEach(button => button.classList.toggle('active', button.dataset.adminUserTab === tab));
    $('adminUserFilters').innerHTML = '';
    $('adminUserContent').innerHTML = emptyCard('Loading…');
    const username = app.adminUsername;
    try {
    if (tab === 'overview' || tab === 'safety') {
      const user = knownUser || (await api('/api/admin/user', { query: { username } })).user;
      if (tab === 'overview') renderAdminUserOverview(user); else renderAdminUserSafety(user);
    } else if (tab === 'metrics') renderAdminUserMetrics(await api('/api/admin/user/metrics', { query: { username } }));
    else if (tab === 'runs') {
      const data = await api('/api/admin/user/runs', { query: { username } });
      app.adminUserRuns = data.attempts || [];
      renderAdminUserRuns();
    } else if (tab === 'uploads') {
      const data = await api('/api/admin/user/uploads', { query: { username } });
      $('adminUserContent').innerHTML = (data.uploads || []).length ? `<div class="admin-card-list">${data.uploads.map(x => uploadCard(x, false)).join('')}</div>` : emptyCard('This user has no uploads.');
    } else if (tab === 'animations') {
      const data = await api('/api/admin/user/animations', { query: { username } });
      $('adminUserFilters').innerHTML = `${actionButton('Clear selected skin', 'clear-skin', `data-username="${escapeHtml(username)}"`)}<button class="secondary compact-action" type="button" data-admin-action="rescan-animations" title="Scans the companion animation folders again and refreshes the list of available skins, states, and PNG frames. Use this after manually adding, removing, or fixing animation files.">Rescan Animation Files</button>`;
      $('adminUserContent').innerHTML = (data.skins || []).length ? `<div class="admin-card-list">${data.skins.map(x => animationCard(x, true)).join('')}</div>` : emptyCard('This user has no private animation skins.');
    } else renderAdminUserUnlocks(await api('/api/admin/user/unlocks', { query: { username } }));
      return true;
    } catch (error) {
      $('adminUserFilters').innerHTML = '';
      $('adminUserContent').innerHTML = emptyCard(error.message || 'Could not load this admin section.');
      $('adminUserStatus').textContent = error.message || 'Could not load this admin section.';
      return false;
    }
  }

  function renderAdminUserOverview(user) {
    $('adminUserContent').innerHTML = `<article class="panel admin-overview">${metricGrid([['Uploads', user.uploadCount], ['Run attempts', user.runAttemptCount], ['Score attempts', user.scoreAttemptCount], ['Achievements', `${user.achievementsCollected}/${user.totalAchievements}`], ['Titles', `${user.titlesUnlocked}/${user.totalTitles}`], ['Plays', user.totalPlays]])}<dl class="details"><div><dt>AVATAR</dt><dd>${user.hasAvatar ? 'Present' : 'Missing'}</dd></div><div><dt>SELECTED TITLE</dt><dd>${escapeHtml(user.selectedTitle || 'None')}</dd></div><div><dt>FEATURED ACHIEVEMENT</dt><dd>${escapeHtml(user.featuredAchievement || 'None')}</dd></div><div><dt>SELECTED SKIN</dt><dd>${escapeHtml(user.selectedSkin || 'None')}</dd></div><div><dt>CREATED</dt><dd>${adminDate(user.createdAt)}</dd></div><div><dt>LAST SEEN</dt><dd>${adminDate(user.lastSeen)}</dd></div></dl>${adminButtons([actionButton('Open public profile', 'public-profile', `data-username="${escapeHtml(user.username)}"`), actionButton('Clear title', 'clear-title', `data-username="${escapeHtml(user.username)}"`), actionButton('Clear featured', 'clear-featured', `data-username="${escapeHtml(user.username)}"`), actionButton('Clear skin', 'clear-skin', `data-username="${escapeHtml(user.username)}"`), actionButton('Reset avatar', 'reset-avatar', `data-username="${escapeHtml(user.username)}"`, true)])}</article>`;
  }

  function renderAdminUserMetrics(data) {
    const run = data.aggregateRunMetrics || {};
    const runItems = Object.entries(run).map(([key, value]) => {
      const notTracked = value === -1 && ['globalRecordsEverAchieved', 'weeklyChallengesWon'].includes(key);
      const formatted = notTracked ? 'Not tracked' : value === -1 && key.toLowerCase().includes('rank') ? 'No rank' : typeof value === 'number' && !Number.isInteger(value) ? value.toFixed(3) : value;
      return [key.replace(/([A-Z])/g, ' $1'), formatted];
    });
    const profiles = (data.profileMetrics || []).map(item => [item.name, item.available ? item.value : 'Unavailable']);
    const breakdown = (title, rows) => `<section class="panel"><h2>${title}</h2><div class="admin-table-wrap"><table class="admin-table"><thead><tr><th>Group</th><th>Attempts</th><th>C/F/Q/A</th><th>Best</th><th>Avg progress</th></tr></thead><tbody>${(rows || []).map(row => `<tr><td>${escapeHtml(row.key)}</td><td>${row.attempts}</td><td>${row.clears}/${row.fails}/${row.quits}/${row.aborted}</td><td>${Number(row.bestScore || 0).toLocaleString()}</td><td>${(Number(row.averageProgress || 0) * 100).toFixed(1)}%</td></tr>`).join('')}</tbody></table></div></section>`;
    const debug = [...(data.titles || []), ...(data.achievements || [])].map(item => `<details class="panel admin-definition ${item.conditionPassed ? 'condition-pass' : 'condition-fail'}"><summary><span>${escapeHtml(item.kind)} · ${escapeHtml(item.displayName)}</span><span class="admin-presence ${item.unlocked ? 'ok' : ''}">${item.unlocked ? 'Unlocked' : 'Locked'} · ${item.conditionPassed ? 'PASS' : 'FAIL'}</span></summary><p>${escapeHtml(item.conditionSummary)}</p><ul class="admin-condition-list">${(item.requirements || []).map(req => `<li class="${req.passed ? 'pass' : 'fail'}"><strong>${req.passed ? 'PASS' : 'FAIL'} · ${escapeHtml(req.metric)}</strong><span>Current ${Number(req.currentValue).toFixed(3)} · ${escapeHtml(req.comparison)} ${Number(req.expectedValue).toFixed(3)}</span><small>${escapeHtml(req.summary)}</small></li>`).join('') || '<li>No requirements.</li>'}</ul></details>`).join('');
    $('adminUserContent').innerHTML = `<section><h2>Profile Metrics</h2>${metricGrid(profiles)}</section><section><h2>Aggregate Run Metrics</h2>${metricGrid(runItems)}</section>${breakdown('Metrics by Difficulty', data.byDifficulty)}${breakdown('Metrics by End Reason', data.byEndReason)}${breakdown('Top Tracks', data.topTracks)}<section><h2>Unlock Condition Debug</h2><div class="admin-definition-list">${debug || emptyCard('No unlock definitions.')}</div></section>`;
  }

  function renderAdminUserRuns() {
    const reasons = ['all', 'leaderboard', 'cleared', 'failed', 'quit', 'aborted'];
    const difficulties = [...new Set(app.adminUserRuns.map(x => x.difficulty).filter(Boolean))].sort();
    const tracks = [...new Set(app.adminUserRuns.map(x => x.trackTitle || x.trackId).filter(Boolean))].sort();
    $('adminUserFilters').innerHTML = `<select id="adminRunReason" data-admin-run-filter>${reasons.map(x => `<option value="${x}">${x}</option>`).join('')}</select><select id="adminRunDifficulty" data-admin-run-filter><option value="">All difficulties</option>${difficulties.map(x => `<option>${escapeHtml(x)}</option>`).join('')}</select><select id="adminRunTrack" data-admin-run-filter><option value="">All tracks</option>${tracks.map(x => `<option>${escapeHtml(x)}</option>`).join('')}</select>`;
    renderAdminFilteredRuns();
  }

  function renderAdminFilteredRuns() {
    const reason = $('adminRunReason')?.value || 'all';
    const difficulty = $('adminRunDifficulty')?.value || '';
    const track = $('adminRunTrack')?.value || '';
    const rows = app.adminUserRuns.filter(run => {
      const end = String(run.endReason || '').toLowerCase();
      if (reason === 'leaderboard' && !run.isLeaderboardScore) return false;
      if (!['all', 'leaderboard'].includes(reason) && end !== reason) return false;
      if (difficulty && run.difficulty !== difficulty) return false;
      if (track && (run.trackTitle || run.trackId) !== track) return false;
      return true;
    });
    $('adminUserContent').innerHTML = rows.length ? `<div class="admin-table-wrap"><table class="admin-table"><thead><tr><th>Date</th><th>Track</th><th>Difficulty</th><th>End</th><th>Progress</th><th>Score</th><th>Combo</th><th>P/G/B/M</th><th>Flags</th></tr></thead><tbody>${rows.map(run => `<tr><td>${adminDate(run.endedAtUtc || run.startedAtUtc)}</td><td>${escapeHtml(run.trackTitle || run.trackId)}</td><td>${escapeHtml(run.difficulty)}</td><td>${escapeHtml(run.endReason)}</td><td>${(Number(run.progressNormalized || 0) * 100).toFixed(1)}%</td><td>${Number(run.score || 0).toLocaleString()}</td><td>${Number(run.maxCombo || 0)}</td><td>${run.perfectCount}/${run.goodCount}/${run.badCount}/${run.missCount}</td><td>${run.isLeaderboardScore ? 'Leaderboard ' : ''}${run.wasWeeklyChallenge ? `Weekly ${escapeHtml(run.weeklyChallengeId || '')}` : ''}</td></tr>`).join('')}</tbody></table></div>` : emptyCard('No attempts match these filters.');
  }

  function renderAdminUserUnlocks(data) {
    const renderSection = (title, items) => `<section><h2>${title}</h2><div class="admin-definition-list">${items.map(item => definitionCard(item, app.adminUsername)).join('') || emptyCard('None.')}</div></section>`;
    const titles = data.titles || [], achievements = data.achievements || [];
    $('adminUserFilters').innerHTML = `${actionButton('Recalculate this user’s unlocks', 'recalculate-user', `data-username="${escapeHtml(app.adminUsername)}"`)}${actionButton('Clear invalid selected title', 'clear-invalid-title', `data-username="${escapeHtml(app.adminUsername)}"`)}${actionButton('Clear invalid featured achievement', 'clear-invalid-featured', `data-username="${escapeHtml(app.adminUsername)}"`)}`;
    const selected = titles.find(x => x.id === data.selectedTitleId);
    const featured = achievements.find(x => x.id === data.featuredAchievementId);
    $('adminUserContent').innerHTML = `${metricGrid([['Selected Title', selected?.displayName || 'None'], ['Featured Achievement', featured?.displayName || 'None']])}${renderSection('Unlocked Titles', titles.filter(x => x.unlocked))}${renderSection('Locked Titles', titles.filter(x => !x.unlocked))}${renderSection('Unlocked Achievements', achievements.filter(x => x.unlocked))}${renderSection('Locked Achievements', achievements.filter(x => !x.unlocked))}`;
  }

  function renderAdminUserSafety(user) {
    $('adminUserContent').innerHTML = `<article class="panel"><span class="eyebrow">SAFE MAINTENANCE · ${escapeHtml(user.username)}</span><p class="muted">Destructive actions require confirmation. No account-wide delete is available.</p>${adminButtons([actionButton('Reset avatar', 'reset-avatar', `data-username="${escapeHtml(user.username)}"`, true), actionButton('Clear selected title', 'clear-title', `data-username="${escapeHtml(user.username)}"`), actionButton('Clear featured achievement', 'clear-featured', `data-username="${escapeHtml(user.username)}"`), actionButton('Clear selected animation skin', 'clear-skin', `data-username="${escapeHtml(user.username)}"`), actionButton('Recalculate unlocks', 'recalculate-user', `data-username="${escapeHtml(user.username)}"`), actionButton('Rebuild / recompute metrics', 'rebuild-metrics', `data-username="${escapeHtml(user.username)}"`)])}</article>`;
  }

  function updateAdminWeeklyDifficulty() {
    const track = $('adminWeeklyTrack');
    const difficulty = $('adminWeeklyDifficulty');
    if (!track || !difficulty) return;
    const values = (track.selectedOptions[0]?.dataset.difficulties || '').split(',').filter(Boolean);
    [...difficulty.options].forEach(option => option.disabled = !values.includes(option.value));
    if (!values.includes(difficulty.value)) difficulty.value = values[0] || '';
  }

  async function adminPost(path, body, messageTarget = $('adminStatus')) {
    const result = await api(path, { method: 'POST', body });
    if (messageTarget) messageTarget.textContent = result.message || 'Admin action completed.';
    return result;
  }

  async function handleAdminAction(button) {
    const action = button.dataset.adminAction;
    const username = button.dataset.username || app.adminUsername;
    const trackId = button.dataset.trackId || '';
    const difficulty = button.dataset.difficulty || '';
    const sourceId = button.dataset.sourceId || '';
    try {
      if (action === 'open-user') return openAdminUser(username);
      if (action === 'open-user-unlocks') return openAdminUser(username, 'unlocks');
      if (action === 'public-profile') { showPage('players'); return openPublicProfile(username); }
      if (action === 'track-info') {
        const data = await api('/api/track-info', { query: { trackId } });
        $('adminStatus').textContent = `${data.title || trackId} · ${data.artist || 'Unknown'} · ${(data.availableDifficulties || []).join(', ')}`;
        return;
      }
      if (action === 'weekly-from-track') { app.adminTab = 'weekly'; await loadAdminTab('weekly'); $('adminWeeklyTrack').value = trackId; updateAdminWeeklyDifficulty(); $('adminWeeklyDifficulty').value = difficulty; return; }
      if (action === 'clear-title') await adminPost('/api/admin/user/clear-title', { username });
      else if (action === 'clear-featured') await adminPost('/api/admin/user/clear-featured-achievement', { username });
      else if (action === 'clear-invalid-title') await adminPost('/api/admin/user/clear-invalid-title', { username });
      else if (action === 'clear-invalid-featured') await adminPost('/api/admin/user/clear-invalid-featured-achievement', { username });
      else if (action === 'grant-title') await adminPost('/api/admin/user/grant-title', { username, definitionId: button.dataset.definitionId }, $('adminUserStatus'));
      else if (action === 'revoke-title') { if (!confirm(`Revoke this title from ${username}?`)) return; await adminPost('/api/admin/user/revoke-title', { username, definitionId: button.dataset.definitionId }, $('adminUserStatus')); }
      else if (action === 'grant-achievement') await adminPost('/api/admin/user/grant-achievement', { username, definitionId: button.dataset.definitionId }, $('adminUserStatus'));
      else if (action === 'revoke-achievement') { if (!confirm(`Revoke this achievement from ${username}?`)) return; await adminPost('/api/admin/user/revoke-achievement', { username, definitionId: button.dataset.definitionId }, $('adminUserStatus')); }
      else if (action === 'clear-skin') await adminPost('/api/admin/user/clear-skin', { username });
      else if (action === 'select-skin') await adminPost('/api/admin/user/select-skin', { username, skinId: button.dataset.skinId });
      else if (action === 'reset-avatar') { if (!confirm(`Reset ${username}'s avatar?`)) return; await adminPost('/api/admin/user/reset-avatar', { username, confirm: true }); }
      else if (action === 'delete-upload') { if (!confirm(`Permanently delete uploaded track ${trackId}?`)) return; await adminPost('/api/admin/upload/delete', { trackId, confirm: true }); }
      else if (action === 'delete-animation-state') { if (!confirm('Delete this private uploaded animation state?')) return; await adminPost('/api/admin/user/delete-animation-state', { username, skinId: button.dataset.skinId, state: button.dataset.state, confirm: true }); }
      else if (action === 'rescan-tracks') await adminPost('/api/admin/rescan-tracks', {});
      else if (action === 'rescan-animations') await adminPost('/api/admin/rescan-animations', {});
      else if (action === 'select-track') await adminPost('/api/admin/track/select', { trackId, difficulty });
      else if (action === 'archive-weekly') { if (!confirm('Archive the current weekly challenge?')) return; await adminPost('/api/admin/weekly/archive', { confirm: true }); }
      else if (action === 'delete-announcement') { if (!confirm('Delete this announcement from every player inbox?')) return; await adminPost('/api/admin/notifications/delete', { sourceId }); }
      else if (action === 'recalculate-all') await adminPost('/api/admin/recalculate-unlocks', {});
      else if (action === 'clear-invalid') await adminPost('/api/admin/clear-invalid-selections', {});
      else if (action === 'recalculate-user') await adminPost('/api/admin/user/recalculate-unlocks', { username }, $('adminUserStatus'));
      else if (action === 'rebuild-metrics') await adminPost('/api/admin/user/rebuild-metrics', { username }, $('adminUserStatus'));
      if (app.adminUsername) await openAdminUser(app.adminUsername, app.adminUserTab); else await loadAdminTab(app.adminTab);
    } catch (error) {
      (app.adminUsername ? $('adminUserStatus') : $('adminStatus')).textContent = error.message;
    }
  }
  function showPage(name) {
    if (name === 'admin' && String(app.username || '').toUpperCase() !== 'MICHE') name = 'home';
    document.querySelectorAll('.page').forEach(page => page.classList.toggle('active', page.id === `page-${name}`));
    document.querySelectorAll('nav button').forEach(button => button.classList.toggle('active', button.dataset.page === name));
    $('pageTitle').textContent = ({ home:'HOME', profile:'PROFILE', players:'PLAYER SEARCH', scores:'MY SCORES', uploads:'MY UPLOADS', weekly:'WEEKLY CHALLENGE', leaderboard:'LEADERBOARD', upload:'UPLOAD MUSIC', settings:'SETTINGS', admin:'ADMIN' })[name] || name.toUpperCase();
    closeMenu();
    if (name === 'scores') renderScores();
    if (name === 'profile') { loadProfile(); loadAnimationStates(); loadDogAnimations(); }
    if (name === 'uploads') renderUploads();
    if (name === 'weekly') { loadWeeklyChallenge(); loadWeeklyLeaderboard(); }
    if (name === 'leaderboard') renderLeaderboard();
    if (name === 'settings') loadNotificationSettings();
    if (name === 'admin') openAdmin();
  }
  function toggleMenu() {
    const open = !$('sideMenu').classList.contains('open');
    $('sideMenu').classList.toggle('open', open); $('menuShade').classList.toggle('open', open);
    $('sideMenu').setAttribute('aria-hidden', String(!open)); $('menuButton').setAttribute('aria-expanded', String(open));
  }
  function closeMenu() { $('sideMenu').classList.remove('open'); $('menuShade').classList.remove('open'); $('sideMenu').setAttribute('aria-hidden','true'); $('menuButton').setAttribute('aria-expanded','false'); }

  $('menuButton').addEventListener('click', toggleMenu);
  $('headerProfile').addEventListener('click', () => showPage('profile'));
  $('notificationBell').addEventListener('click', async event => {
    event.stopPropagation();
    const opening = $('notificationPanel').classList.contains('hidden');
    $('notificationPanel').classList.toggle('hidden', !opening);
    $('notificationBell').setAttribute('aria-expanded', String(opening));
    if (opening) await loadNotifications();
  });
  $('notificationPanel').addEventListener('click', event => event.stopPropagation());
  document.addEventListener('click', () => { $('notificationPanel').classList.add('hidden'); $('notificationBell').setAttribute('aria-expanded', 'false'); });
  $('notificationList').addEventListener('click', async event => {
    const read = event.target.closest('[data-notification-read]');
    const action = event.target.closest('[data-notification-action]');
    const remove = event.target.closest('[data-notification-delete]');
    try {
      if (read) await markNotificationRead(read.dataset.notificationRead);
      if (action) { await markNotificationRead(action.dataset.notificationId); openNotificationAction(action.dataset.notificationAction, action.dataset.notificationTarget); }
      if (remove) await deleteNotification(remove.dataset.notificationDelete);
    } catch (_) {}
  });
  let notificationSwipe = null;
  $('notificationList').addEventListener('touchstart', event => {
    const item = event.target.closest('[data-notification-item]');
    const touch = event.changedTouches[0];
    notificationSwipe = item && touch ? { item, x: touch.clientX, y: touch.clientY } : null;
  }, { passive: true });
  $('notificationList').addEventListener('touchmove', event => {
    if (!notificationSwipe) return;
    const touch = event.changedTouches[0];
    notificationSwipe.item.classList.toggle('swiping', Boolean(touch && touch.clientX < notificationSwipe.x - 25));
  }, { passive: true });
  $('notificationList').addEventListener('touchend', async event => {
    if (!notificationSwipe) return;
    const swipe = notificationSwipe;
    notificationSwipe = null;
    swipe.item.classList.remove('swiping');
    const touch = event.changedTouches[0];
    if (!touch || swipe.x - touch.clientX < 70 || Math.abs(swipe.x - touch.clientX) <= Math.abs(swipe.y - touch.clientY)) return;
    try { await deleteNotification(swipe.item.dataset.notificationItem); } catch (_) {}
  }, { passive: true });
  $('markAllNotificationsRead').addEventListener('click', async () => {
    try { await api('/api/notifications/read-all', { method: 'POST', body: {} }); await loadNotifications(); } catch (_) {}
  });
  $('deleteAllNotifications').addEventListener('click', async () => {
    if (!app.notifications.length || !confirm('Delete all of your notifications?')) return;
    try { await api('/api/notifications/delete-all', { method: 'POST', body: {} }); await loadNotifications(); } catch (_) {}
  });
  $('menuShade').addEventListener('click', closeMenu);
  document.querySelectorAll('nav button').forEach(button => button.addEventListener('click', () => {
    showPage(button.dataset.page);
    if (button.dataset.page === 'players') showPlayerSearch();
  }));
  document.addEventListener('click', event => {
    const target = event.target.closest('[data-public-profile]');
    if (target) openPublicProfile(target.dataset.publicProfile);
  });
  document.addEventListener('click', event => {
    const target = event.target.closest('[data-admin-action]');
    if (target) handleAdminAction(target);
  });
  document.addEventListener('change', event => {
    if (event.target.matches('[data-admin-run-filter]')) renderAdminFilteredRuns();
    if (event.target.id === 'adminWeeklyTrack') updateAdminWeeklyDifficulty();
  });
  document.addEventListener('input', event => {
    if (event.target.closest('#adminNotificationForm')) updateAdminNotificationPreview();
  });
  document.addEventListener('submit', async event => {
    if (event.target.id === 'adminNotificationForm') {
      event.preventDefault();
      if (!confirm('Send this in-app notification to all eligible registered players?')) return;
      const button = event.target.querySelector('button[type="submit"]');
      button.disabled = true;
      try {
        const result = await adminPost('/api/admin/notifications/broadcast', { title: $('adminNotificationTitle').value, message: $('adminNotificationMessage').value, actionType: $('adminNotificationActionType').value, actionTarget: $('adminNotificationActionTarget').value });
        $('adminStatus').textContent = result.duplicateSuppressed ? 'Duplicate send suppressed.' : `Sent to ${Number(result.recipientCount || 0)} player(s).`;
        await renderAdminNotifications();
      } catch (error) { $('adminStatus').textContent = error.message; }
      finally { button.disabled = false; }
      return;
    }
    if (event.target.id !== 'adminWeeklyForm') return;
    event.preventDefault();
    try {
      await adminPost('/api/admin/weekly/set', {
        trackId: $('adminWeeklyTrack').value,
        difficulty: $('adminWeeklyDifficulty').value,
        startUtc: new Date($('adminWeeklyStart').value).toISOString(),
        endUtc: new Date($('adminWeeklyEnd').value).toISOString()
      });
      await loadAdminTab('weekly');
    } catch (error) { $('adminStatus').textContent = error.message; }
  });
  document.querySelectorAll('[data-admin-tab]').forEach(button => button.addEventListener('click', () => loadAdminTab(button.dataset.adminTab)));
  document.querySelectorAll('[data-admin-user-tab]').forEach(button => button.addEventListener('click', () => loadAdminUserTab(button.dataset.adminUserTab)));
  $('adminUserBack').addEventListener('click', () => loadAdminTab('people'));
  $('adminLoginForm').addEventListener('submit', async event => {
    event.preventDefault();
    $('adminLoginButton').disabled = true;
    $('adminLoginStatus').textContent = '';
    try {
      const result = await api('/api/admin/login', { method: 'POST', body: { username: app.username, password: $('adminPasswordInput').value } });
      app.adminToken = result.token || '';
      if (!app.adminToken) throw new Error('The server did not issue an admin token.');
      sessionStorage.setItem(adminTokenStorage, app.adminToken);
      $('adminPasswordInput').value = '';
      showAdminShell();
      await loadAdminTab('people');
    } catch (error) { clearAdminSession(); $('adminLoginStatus').textContent = error.message; }
    finally { $('adminLoginButton').disabled = false; }
  });
  $('adminLogoutButton').addEventListener('click', async () => {
    try { await api('/api/admin/logout', { method: 'POST', body: {} }); } catch (_) {}
    clearAdminSession();
  });
  $('playerSearchInput').addEventListener('input', event => { event.target.value = event.target.value.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 5); });
  $('playerSearchForm').addEventListener('submit', searchPlayers);
  $('publicProfileBack').addEventListener('click', showPlayerSearch);
  document.querySelectorAll('[data-home-tab]').forEach(button => button.addEventListener('click', () => {
    document.querySelectorAll('[data-home-tab]').forEach(item => item.classList.toggle('active', item === button));
    document.querySelectorAll('.home-tab').forEach(tab => tab.classList.toggle('active', tab.id === `home-tab-${button.dataset.homeTab}`));
    loadCurrentContext();
  }));
  document.querySelectorAll('[data-profile-tab]').forEach(button => button.addEventListener('click', () => {
    document.querySelectorAll('[data-profile-tab]').forEach(item => item.classList.toggle('active', item === button));
    document.querySelectorAll('.profile-tab').forEach(tab => tab.classList.toggle('active', tab.id === `profile-tab-${button.dataset.profileTab}`));
    if (button.dataset.profileTab === 'animation') { loadAnimationStates(); loadDogAnimations(); }
  }));
  document.querySelectorAll('[data-weekly-tab]').forEach(button => button.addEventListener('click', () => {
    document.querySelectorAll('[data-weekly-tab]').forEach(item => item.classList.toggle('active', item === button));
    document.querySelectorAll('.weekly-tab').forEach(tab => tab.classList.toggle('active', tab.id === `weekly-tab-${button.dataset.weeklyTab}`));
    if (button.dataset.weeklyTab === 'leaderboard') loadWeeklyLeaderboard();
    else loadWeeklyChallenge();
  }));
  document.querySelectorAll('[data-score-filter]').forEach(button => button.addEventListener('click', () => {
    app.scoreFilter = button.dataset.scoreFilter;
    document.querySelectorAll('[data-score-filter]').forEach(item => item.classList.toggle('active', item === button));
    renderProfileScores();
  }));
  $('achievementGrid').addEventListener('click', async event => {
    const button = event.target.closest('[data-feature-achievement]');
    if (!button || button.disabled) return;
    button.disabled = true;
    try { await api('/api/profile/featured-achievement', { method: 'POST', body: { id: button.dataset.featureAchievement } }); await loadProfile(); }
    catch (error) { button.textContent = error.message; }
  });
  $('titleList').addEventListener('click', async event => {
    const button = event.target.closest('[data-select-title]');
    if (!button || button.disabled) return;
    button.disabled = true;
    try { await api('/api/profile/title', { method: 'POST', body: { id: button.dataset.selectTitle } }); await loadProfile(); }
    catch (error) { button.textContent = error.message; }
  });
  $('clearFeaturedAchievement').addEventListener('click', async () => {
    try { await api('/api/profile/featured-achievement', { method: 'POST', body: { id: '' } }); await loadProfile(); }
    catch (error) { $('clearFeaturedAchievement').textContent = error.message; }
  });
  $('clearSelectedTitle').addEventListener('click', async () => {
    try { await api('/api/profile/title', { method: 'POST', body: { id: '' } }); await loadProfile(); }
    catch (error) { $('clearSelectedTitle').textContent = error.message; }
  });
  document.querySelectorAll('.difficulty-buttons button').forEach(button => button.addEventListener('click', () => {
    app.difficulty = button.dataset.difficulty;
    document.querySelectorAll('.difficulty-buttons button').forEach(item => item.classList.toggle('active', item === button));
    renderLeaderboard();
  }));
  document.querySelector('[data-difficulty="medium"]').classList.add('active');
  $('trackSelect').addEventListener('change', renderLeaderboard);
  $('weeklyLeaderboardMode').addEventListener('change', event => {
    app.weeklyMode = event.target.value === 'all' ? 'all' : 'best';
    localStorage.setItem(storage.weeklyMode, app.weeklyMode);
    loadWeeklyLeaderboard();
  });
  $('weeklySelectButton').addEventListener('click', async () => {
    const button = $('weeklySelectButton');
    button.disabled = true;
    $('weeklyStatus').textContent = 'Selecting challenge on the arcade…';
    try {
      const result = await api('/api/weekly/select', { method: 'POST', body: {} });
      $('weeklyStatus').textContent = result.message || 'Weekly challenge selected.';
      setTimeout(() => { loadWeeklyChallenge(); fallbackState(); }, 350);
    } catch (error) { $('weeklyStatus').textContent = error.message; loadWeeklyChallenge(); }
  });
  ['homeLeaderboardView','leaderboardView'].forEach(id => $(id).addEventListener('change', event => {
    app.leaderboardView = normalizeLeaderboardView(event.target.value);
    localStorage.setItem(storage.leaderboardView, app.leaderboardView);
    $('homeLeaderboardView').value = app.leaderboardView;
    $('leaderboardView').value = app.leaderboardView;
    $('weeklyLeaderboardMode').value = app.weeklyMode;
    loadCurrentContext();
    renderLeaderboard();
  }));
  $('customStatePreset').addEventListener('change', updateCustomStateUi);
  $('likeButton').addEventListener('click', async () => {
    if (!app.isCurrentPlayer || !app.state || !app.state.trackId) return;
    try {
      const result = await api('/api/track-like', { method: 'POST', body: { trackId: app.state.trackId } });
      app.state.likesTotal = result.likesTotal;
      app.state.likedByCurrentDevice = true;
      renderState(app.state);
      await loadTracks();
    } catch (error) { $('likeButton').textContent = error.message; }
  });
  $('applySort').addEventListener('click', async () => {
    if (!app.isCurrentPlayer) return;
    const button = $('applySort');
    button.disabled = true;
    try { await api('/api/track-sort', { method: 'POST', body: { sortMode: $('sortMode').value } }); button.textContent = 'Applied'; }
    catch (error) { button.textContent = error.message; }
    setTimeout(() => { button.disabled = false; button.textContent = 'Apply'; }, 1500);
  });
  $('logoutPlayer').addEventListener('click', async () => {
    try { await api('/api/session/logout', { method: 'POST', body: {} }); } catch (_) {}
    app.isCurrentPlayer = false;
    renderSession();
    await fallbackState();
  });
  $('volume').addEventListener('input', event => {
    app.phoneVolume = Number(event.target.value);
    $('spectatorAudio').volume = app.phoneVolume;
    $('homeLeaderboardView').value = app.leaderboardView;
    $('leaderboardView').value = app.leaderboardView;
    $('volumeValue').textContent = `${Math.round(app.phoneVolume * 100)}%`;
    localStorage.setItem(storage.volume, String(app.phoneVolume));
  });
  $('listenButton').addEventListener('click', () => {
    app.listenEnabled = !app.listenEnabled;
    if (!app.listenEnabled) {
      $('spectatorAudio').pause();
      $('listenButton').textContent = 'Listen on phone';
      $('audioStatus').textContent = 'Phone audio stopped. Unity audio was not changed.';
      return;
    }
    $('listenButton').textContent = 'Stop phone audio';
    syncPhoneAudio(app.state || {}, Boolean(app.state && app.state.trackId));
  });
  $('spectatorAudio').addEventListener('error', () => {
    app.listenEnabled = false;
    $('listenButton').textContent = 'Listen on phone';
    $('audioStatus').textContent = 'Spectator audio is unavailable for this track.';
  });
  $('setupUsername').addEventListener('input', event => { event.target.value = event.target.value.toUpperCase().replace(/[^A-Z0-9]/g,'').slice(0,5); });
  $('settingsUsername').addEventListener('input', event => { event.target.value = event.target.value.toUpperCase().replace(/[^A-Z0-9]/g,'').slice(0,5); });
  $('setupForm').addEventListener('submit', async event => {
    event.preventDefault(); $('setupError').textContent = '';
    try { await register($('setupUsername').value); await claimSessionIfPresent(); await refreshSession(); $('setup').classList.add('hidden'); openEvents(); await fallbackState(); await loadCurrentContext(); await loadTracks(); await loadCapabilities(); await loadProfile(); await loadAnimationStates(); await loadDogAnimations(); }
    catch (error) { $('setupError').textContent = error.message; setConnected(false); }
  });
  $('saveUsername').addEventListener('click', async () => {
    $('settingsError').textContent = '';
    try { await register($('settingsUsername').value); await refreshSession(); await loadCurrentContext(); await loadProfile(); await loadAnimationStates(); await loadDogAnimations(); $('settingsError').textContent = 'Username updated.'; }
    catch (error) { $('settingsError').textContent = error.message; }
  });
  $('notificationSettingsForm').addEventListener('submit', async event => {
    event.preventDefault();
    const button = $('saveNotificationSettings');
    button.disabled = true;
    $('notificationSettingsStatus').textContent = '';
    try {
      const result = await api('/api/notifications/settings', { method: 'POST', body: { titleUnlockedEnabled: $('notifyTitles').checked, achievementUnlockedEnabled: $('notifyAchievements').checked, weeklyScoreBeatenEnabled: $('notifyWeekly').checked, uploadLikedEnabled: $('notifyLikes').checked, adminAnnouncementEnabled: $('notifyAnnouncements').checked } });
      $('notificationSettingsStatus').textContent = result.message || 'Notification settings saved.';
      await loadNotifications();
    } catch (error) { $('notificationSettingsStatus').textContent = error.message; }
    finally { button.disabled = false; }
  });
  $('uploadForm').addEventListener('submit', submitUpload);
  $('youtubeButton').addEventListener('click', submitYouTubeImport);
  $('avatarForm').addEventListener('submit', submitAvatar);
  $('selectSkinButton').addEventListener('click', selectSkin);
  $('animationUploadForm').addEventListener('submit', submitAnimationState);

  async function boot() {
    updateIdentity();
    $('volume').value = app.phoneVolume;
    $('volumeValue').textContent = `${Math.round(app.phoneVolume * 100)}%`;
    $('spectatorAudio').volume = app.phoneVolume;
    $('homeLeaderboardView').value = app.leaderboardView;
    $('leaderboardView').value = app.leaderboardView;
    if (!validUsername(app.username)) {
      app.isRegistered = false;
      renderSession();
      if (app.joinToken) { $('setup').classList.remove('hidden'); return; }
      $('setup').classList.add('hidden');
      openEvents();
      await fallbackState();
      await loadCurrentContext();
      await loadTracks();
      await loadCapabilities();
      await loadProfile();
      await loadAnimationStates();
      await loadDogAnimations();
      return;
    }
    $('setupUsername').value = app.username;
    try {
      await register(app.username);
      try { await claimSessionIfPresent(); }
      catch (joinError) { app.joinError = joinError.message; $('settingsError').textContent = `QR login failed: ${joinError.message}`; app.joinToken = ''; history.replaceState({}, document.title, location.pathname); }
      await refreshSession();
      $('setup').classList.add('hidden');
      openEvents();
      await fallbackState();
      await loadCurrentContext();
      await loadTracks();
      await loadCapabilities();
      await loadProfile();
      await loadAnimationStates();
      await loadDogAnimations();
    } catch (error) {
      $('setup').classList.remove('hidden'); $('setupError').textContent = `Cannot reach the game: ${error.message}`; setConnected(false);
    }
  }
  setInterval(() => { if (!app.connected) fallbackState(); }, 2500);
  setInterval(() => { if (app.connected) loadCurrentContext(); }, 1000);
  setInterval(() => { if (app.connected && app.isRegistered) loadNotifications(); }, 15000);
  setInterval(updateWeeklyCountdown, 1000);
  boot();
})();
