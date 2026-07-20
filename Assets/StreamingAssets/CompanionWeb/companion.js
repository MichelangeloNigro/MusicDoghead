(() => {
  'use strict';
  const storage = { device: 'dogbeat.companion.deviceId', username: 'dogbeat.companion.username', volume: 'dogbeat.companion.phoneVolume' };
  const $ = id => document.getElementById(id);
  const storedVolume = Number(localStorage.getItem(storage.volume) ?? 1);
  const app = {
    deviceId: localStorage.getItem(storage.device) || createDeviceId(),
    username: (localStorage.getItem(storage.username) || '').toUpperCase(),
    state: null,
    tracks: [],
    difficulty: 'medium',
    connected: false,
    youtubeEnabled: false,
    listenEnabled: false,
    phoneVolume: Number.isFinite(storedVolume) ? Math.max(0, Math.min(1, storedVolume)) : 1,
    events: null,
    leaderboardTimer: null,
    dogAnimations: { sleeping: [], running: [] },
    dogAnimationFps: 10,
    dogAnimationTimer: null,
    dogAnimationState: '',
    dogAnimationFrame: 0,
    dogFailedStates: new Set()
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
    const response = await fetch(query(path, options.query), {
      method: options.method || 'GET',
      headers: options.body ? { 'Content-Type': 'application/json' } : undefined,
      body: options.body ? JSON.stringify({ deviceId: app.deviceId, ...options.body }) : undefined,
      cache: 'no-store'
    });
    const data = await response.json().catch(() => ({ error: 'Invalid response from game.' }));
    if (!response.ok) throw new Error(data.error || `Request failed (${response.status})`);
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
    localStorage.setItem(storage.username, app.username);
    updateIdentity();
    return result;
  }
  function updateIdentity() {
    $('menuUsername').textContent = app.username || '-----';
    $('scoresUsername').textContent = app.username || '-----';
    $('settingsUsername').value = app.username || '';
    $('deviceId').textContent = app.deviceId.length > 18 ? `${app.deviceId.slice(0, 8)}…${app.deviceId.slice(-6)}` : app.deviceId;
  }
  function formatTime(seconds) {
    const safe = Math.max(0, Number(seconds) || 0);
    return `${Math.floor(safe / 60)}:${Math.floor(safe % 60).toString().padStart(2, '0')}`;
  }
  function stopDogSequence() {
    if (app.dogAnimationTimer) clearInterval(app.dogAnimationTimer);
    app.dogAnimationTimer = null;
  }
  function useCssDog() {
    stopDogSequence();
    $('dog').classList.remove('png-sequence');
    $('dogFrame').classList.add('hidden');
    $('dogFrame').removeAttribute('src');
  }
  function playDogSequence(requestedState) {
    const state = requestedState === 'running' ? 'running' : 'sleeping';
    const frames = app.dogAnimations[state] || [];
    if (!frames.length || app.dogFailedStates.has(state)) {
      app.dogAnimationState = state;
      useCssDog();
      return;
    }
    if (app.dogAnimationState === state && $('dog').classList.contains('png-sequence')) return;
    stopDogSequence();
    app.dogAnimationState = state;
    app.dogAnimationFrame = 0;
    const image = $('dogFrame');
    image.onerror = () => {
      app.dogFailedStates.add(state);
      useCssDog();
    };
    $('dog').classList.add('png-sequence');
    image.classList.remove('hidden');
    image.src = frames[0];
    if (frames.length > 1) {
      app.dogAnimationTimer = setInterval(() => {
        app.dogAnimationFrame = (app.dogAnimationFrame + 1) % frames.length;
        image.src = frames[app.dogAnimationFrame];
      }, Math.max(16, Math.round(1000 / app.dogAnimationFps)));
    }
  }
  async function loadDogAnimations() {
    try {
      const config = await api('/api/dog-animation-config');
      app.dogAnimationFps = Math.max(1, Math.min(60, Number(config.fps) || 10));
      app.dogAnimations.sleeping = config.enabled && config.animations ? (config.animations.sleeping || []) : [];
      app.dogAnimations.running = config.enabled && config.animations ? (config.animations.running || []) : [];
      app.dogFailedStates.clear();
      [...app.dogAnimations.sleeping, ...app.dogAnimations.running].forEach(url => { const frame = new Image(); frame.src = url; });
      playDogSequence(app.state && app.state.dogState);
    } catch (_) {
      app.dogAnimations = { sleeping: [], running: [] };
      useCssDog();
    }
  }
  function renderState(state) {
    const previous = app.state;
    app.state = state;
    setConnected(true);
    $('gameScreen').textContent = (state.screen || 'unknown').replace(/_/g, ' ');
    const hasTrack = Boolean(state.trackTitle) && ['gameplay','pause','track_starting','results','name_entry','leaderboard'].includes(state.screen);
    $('nothingPlaying').classList.toggle('hidden', hasTrack);
    $('nowPlaying').classList.toggle('hidden', !hasTrack);
    $('liveStats').classList.toggle('hidden', !hasTrack);
    $('dog').classList.toggle('running', state.dogState === 'running');
    $('dog').classList.toggle('sleeping', state.dogState !== 'running');
    $('dog').setAttribute('aria-label', state.dogState === 'running' ? 'Dog running' : 'Dog sleeping');
    playDogSequence(state.dogState);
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
      $('trackTitle').textContent = state.trackTitle;
      $('trackArtist').textContent = state.artist || (state.isPlaying ? 'Playing on the arcade' : state.screen.replace(/_/g, ' '));
      $('difficulty').textContent = state.difficulty || '—';
      $('playbackTime').textContent = formatTime(state.playbackTime);
      $('duration').textContent = formatTime(state.duration);
      $('playbackFill').style.width = `${state.duration > 0 ? Math.min(100, state.playbackTime / state.duration * 100) : 0}%`;
      $('score').textContent = Number(state.score || 0).toLocaleString();
      $('combo').textContent = Number(state.combo || 0).toLocaleString();
      $('rank').textContent = state.rankPosition > 0 ? `#${state.rankPosition}` : '—';
    }
    syncPhoneAudio(state, hasTrack);
    const leaderboardVisible = $('page-leaderboard').classList.contains('active');
    const leaderboardChanged = !previous || previous.trackId !== state.trackId || previous.difficulty !== state.difficulty || previous.screen !== state.screen || previous.score !== state.score;
    if (leaderboardVisible && leaderboardChanged) {
      clearTimeout(app.leaderboardTimer);
      app.leaderboardTimer = setTimeout(renderLeaderboard, 250);
    }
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
  async function renderScores() {
    const target = $('scoresList'); target.innerHTML = emptyCard('Loading scores…');
    try {
      const data = await api('/api/my-scores');
      target.innerHTML = data.scores.length ? data.scores.map(score => `<article><h3>${escapeHtml(score.trackTitle)}</h3><div class="card-meta"><span>${score.difficulty ? escapeHtml(score.difficulty.toUpperCase()) : 'ALL DIFFICULTIES'}</span><span>RANK #${score.rankPosition}</span><strong>${Number(score.score).toLocaleString()} PTS</strong></div></article>`).join('') : emptyCard(`No leaderboard scores found for ${app.username}.`);
    } catch (error) { target.innerHTML = emptyCard(error.message); }
  }
  async function renderUploads() {
    const target = $('uploadsList'); target.innerHTML = emptyCard('Loading uploads…');
    try {
      const data = await api('/api/my-uploads');
      target.innerHTML = data.uploads.length ? data.uploads.map(track => `<article><h3>${escapeHtml(track.title)}</h3><div class="card-meta"><span>${escapeHtml(track.artist || 'Unknown artist')}</span><span>${escapeHtml((track.availableDifficulties || []).join(' / ').toUpperCase())}</span><span>${escapeHtml(track.sourceType || 'upload')}</span></div></article>`).join('') : emptyCard('Your uploaded tracks will appear here. Upload generation is coming next.');
    } catch (error) { target.innerHTML = emptyCard(error.message); }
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
      const data = await api('/api/leaderboard', { query: { trackId, difficulty: app.difficulty } });
      target.innerHTML = data.entries.length ? data.entries.map(entry => `<div class="rank-row ${entry.username === app.username ? 'me' : ''}"><strong>#${entry.position}</strong><span>${escapeHtml(entry.username)}</span><span class="points">${Number(entry.score).toLocaleString()}</span></div>`).join('') : emptyCard('No scores yet.');
    } catch (error) { target.innerHTML = emptyCard(error.message); }
  }
  function showPage(name) {
    document.querySelectorAll('.page').forEach(page => page.classList.toggle('active', page.id === `page-${name}`));
    document.querySelectorAll('nav button').forEach(button => button.classList.toggle('active', button.dataset.page === name));
    $('pageTitle').textContent = ({ home:'HOME', scores:'MY SCORES', uploads:'MY UPLOADS', leaderboard:'LEADERBOARD', upload:'UPLOAD MUSIC', settings:'SETTINGS' })[name] || name.toUpperCase();
    closeMenu();
    if (name === 'scores') renderScores();
    if (name === 'uploads') renderUploads();
    if (name === 'leaderboard') renderLeaderboard();
  }
  function toggleMenu() {
    const open = !$('sideMenu').classList.contains('open');
    $('sideMenu').classList.toggle('open', open); $('menuShade').classList.toggle('open', open);
    $('sideMenu').setAttribute('aria-hidden', String(!open)); $('menuButton').setAttribute('aria-expanded', String(open));
  }
  function closeMenu() { $('sideMenu').classList.remove('open'); $('menuShade').classList.remove('open'); $('sideMenu').setAttribute('aria-hidden','true'); $('menuButton').setAttribute('aria-expanded','false'); }

  $('menuButton').addEventListener('click', toggleMenu);
  $('menuShade').addEventListener('click', closeMenu);
  document.querySelectorAll('nav button').forEach(button => button.addEventListener('click', () => showPage(button.dataset.page)));
  document.querySelectorAll('.difficulty-buttons button').forEach(button => button.addEventListener('click', () => {
    app.difficulty = button.dataset.difficulty;
    document.querySelectorAll('.difficulty-buttons button').forEach(item => item.classList.toggle('active', item === button));
    renderLeaderboard();
  }));
  document.querySelector('[data-difficulty="medium"]').classList.add('active');
  $('trackSelect').addEventListener('change', renderLeaderboard);
  $('volume').addEventListener('input', event => {
    app.phoneVolume = Number(event.target.value);
    $('spectatorAudio').volume = app.phoneVolume;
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
    try { await register($('setupUsername').value); $('setup').classList.add('hidden'); openEvents(); await fallbackState(); await loadTracks(); await loadCapabilities(); await loadDogAnimations(); }
    catch (error) { $('setupError').textContent = error.message; setConnected(false); }
  });
  $('saveUsername').addEventListener('click', async () => {
    $('settingsError').textContent = '';
    try { await register($('settingsUsername').value); $('settingsError').textContent = 'Username updated.'; }
    catch (error) { $('settingsError').textContent = error.message; }
  });
  $('uploadForm').addEventListener('submit', submitUpload);
  $('youtubeButton').addEventListener('click', submitYouTubeImport);

  async function boot() {
    updateIdentity();
    $('volume').value = app.phoneVolume;
    $('volumeValue').textContent = `${Math.round(app.phoneVolume * 100)}%`;
    $('spectatorAudio').volume = app.phoneVolume;
    if (!validUsername(app.username)) { $('setup').classList.remove('hidden'); return; }
    $('setupUsername').value = app.username;
    try {
      await register(app.username);
      $('setup').classList.add('hidden');
      openEvents();
      await fallbackState();
      await loadTracks();
      await loadCapabilities();
      await loadDogAnimations();
    } catch (error) {
      $('setup').classList.remove('hidden'); $('setupError').textContent = `Cannot reach the game: ${error.message}`; setConnected(false);
    }
  }
  setInterval(() => { if (!app.connected) fallbackState(); }, 2500);
  boot();
})();
