// LAR Hub Web Dashboard controller.

const LANG_KEY = 'lar_hub_lang';

const I18N = {
    ru: {
        brandSub: 'IRL сервер и модули для Foundry VTT',
        foundryConnected: 'Foundry подключён',
        foundryWaiting: 'Ожидание Foundry',
        playersCount: 'Устройств: {n}',
        checkUpdatesTitle: 'Проверить обновления каталога',
        btnLogs: 'Журнал',
        settingsTitle: 'Настройки LAR Hub',
        downloadUpdate: 'Скачать обновление',
        hubUpdateMsg: 'Доступна новая версия LAR Hub: v{latest} (у вас v{current})',
        tableWifi: 'Стол (Wi-Fi)',
        copyLink: 'Копировать',
        qrBtn: 'QR-код',
        launchCompanionDefault: 'Запустить компаньон',
        launchCompanionSystem: 'Запустить компаньон {system}',
        openMindmap: 'MindMap',
        modulesHeading: 'Модули LAR',
        catalogSynced: 'Каталог обновлён: {time}',
        catalogCached: 'Кэш каталога (нет сети)',
        catalogChecking: 'Проверка обновлений...',
        statusUpToDate: 'Актуально v{v}',
        statusUpdate: 'Обновление v{cur} → v{lat}',
        statusInactive: 'Установлен v{v} (выкл.)',
        statusNotInstalled: 'Не установлен',
        statusLatestOnly: 'Версия v{v}',
        btnManifest: 'Manifest URL',
        btnMarketplace: 'Marketplace',
        btnGitHub: 'GitHub',
        linksComingSoon: 'Ссылки появятся после публикации в catalog.json',
        patreonBtn: 'Поддержать на Patreon',
        qrModalTitle: 'Подключение телефонов',
        logsModalTitle: 'Журнал сервера',
        restartServer: 'Перезапустить сервер',
        settingPort: 'Порт сервера',
        settingPortHint: 'По умолчанию 30001 (должен совпадать с настройкой в Foundry)',
        settingOpenOnStart: 'Открывать окно при запуске',
        settingOpenOnStartHint: 'При старте с Windows хаб всё равно запускается в трее',
        settingAutostart: 'Запускать вместе с Windows',
        settingAutostartHint: 'Тихий запуск в трее при входе в систему',
        cancel: 'Отмена',
        saveSettings: 'Сохранить',
        toastLinkCopied: 'Ссылка скопирована: {url}',
        toastManifestCopied: 'Manifest URL скопирован! Вставьте в Foundry → Install Module',
        toastUpdatesChecked: 'Каталог и версии модулей проверены',
        toastSettingsSaved: 'Настройки сохранены',
        toastPortChanged: 'Настройки сохранены. Сервер перезапускается на порту {port}...',
        toastRestarted: 'Сервер перезапущен',
        toastError: 'Не удалось выполнить запрос'
    },
    en: {
        brandSub: 'IRL Server & Foundry VTT Modules',
        foundryConnected: 'Foundry Connected',
        foundryWaiting: 'Waiting for Foundry',
        playersCount: 'Devices: {n}',
        checkUpdatesTitle: 'Check for module updates',
        btnLogs: 'Logs',
        settingsTitle: 'LAR Hub Settings',
        downloadUpdate: 'Download Update',
        hubUpdateMsg: 'New LAR Hub release available: v{latest} (current v{current})',
        tableWifi: 'Table (Wi-Fi)',
        copyLink: 'Copy',
        qrBtn: 'QR Code',
        launchCompanionDefault: 'Launch Companion',
        launchCompanionSystem: 'Launch {system} Companion',
        openMindmap: 'MindMap',
        modulesHeading: 'LAR Modules',
        catalogSynced: 'Catalog synced: {time}',
        catalogCached: 'Cached catalog (offline)',
        catalogChecking: 'Checking updates...',
        statusUpToDate: 'Up to date v{v}',
        statusUpdate: 'Update v{cur} → v{lat}',
        statusInactive: 'Installed v{v} (inactive)',
        statusNotInstalled: 'Not installed',
        statusLatestOnly: 'Latest v{v}',
        btnManifest: 'Manifest URL',
        btnMarketplace: 'Marketplace',
        btnGitHub: 'GitHub',
        linksComingSoon: 'Links will appear once added to catalog.json',
        patreonBtn: 'Support on Patreon',
        qrModalTitle: 'Connect Player Phones',
        logsModalTitle: 'Server Logs',
        restartServer: 'Restart Server',
        settingPort: 'Server Port',
        settingPortHint: 'Default 30001 (must match the URL in Foundry module settings)',
        settingOpenOnStart: 'Open Hub window on launch',
        settingOpenOnStartHint: 'Windows autostart always starts quietly in the tray',
        settingAutostart: 'Start with Windows',
        settingAutostartHint: 'Launch silently in system tray at login',
        cancel: 'Cancel',
        saveSettings: 'Save',
        toastLinkCopied: 'Link copied: {url}',
        toastManifestCopied: 'Manifest URL copied! Paste into Foundry → Install Module',
        toastUpdatesChecked: 'Catalog and module versions checked',
        toastSettingsSaved: 'Settings saved',
        toastPortChanged: 'Settings saved. Restarting server on port {port}...',
        toastRestarted: 'Server restarted',
        toastError: 'Request failed'
    }
};

function detectDefaultLang() {
    try {
        const saved = localStorage.getItem(LANG_KEY);
        if (saved === 'en' || saved === 'ru') return saved;
    } catch (_) {}
    return (navigator.language || 'ru').toLowerCase().startsWith('ru') ? 'ru' : 'en';
}

const state = {
    lang: detectDefaultLang(),
    status: null,
    catalogData: null,
    selectedUrl: '',
    checking: false
};

function t(key, vars = null) {
    const dict = I18N[state.lang] || I18N.ru;
    let out = dict[key] ?? I18N.ru[key] ?? key;
    if (vars) {
        for (const [k, v] of Object.entries(vars)) {
            out = out.replaceAll(`{${k}}`, String(v ?? ''));
        }
    }
    return out;
}

function escapeHtml(str) {
    return String(str ?? '')
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

function showToast(message) {
    const box = document.getElementById('toast-container');
    if (!box) return;
    const el = document.createElement('div');
    el.className = 'toast';
    el.textContent = message;
    box.appendChild(el);
    setTimeout(() => {
        el.style.opacity = '0';
        el.style.transition = 'opacity 0.2s';
        setTimeout(() => el.remove(), 220);
    }, 2800);
}

async function copyText(text) {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch (_) {
        const ta = document.createElement('textarea');
        ta.value = text;
        ta.style.position = 'fixed';
        ta.style.opacity = '0';
        document.body.appendChild(ta);
        ta.select();
        let ok = false;
        try { ok = document.execCommand('copy'); } catch (__) {}
        ta.remove();
        return ok;
    }
}

function applyStaticI18n() {
    document.documentElement.lang = state.lang;
    document.querySelectorAll('[data-i18n]').forEach(el => {
        el.textContent = t(el.dataset.i18n);
    });
    document.querySelectorAll('[data-i18n-title]').forEach(el => {
        el.title = t(el.dataset.i18nTitle);
    });
    const langBtn = document.getElementById('btn-lang');
    if (langBtn) langBtn.textContent = state.lang.toUpperCase();
}

function toggleLanguage() {
    state.lang = state.lang === 'ru' ? 'en' : 'ru';
    try { localStorage.setItem(LANG_KEY, state.lang); } catch (_) {}
    applyStaticI18n();
    renderStatus();
    renderCatalog();
}

function renderStatus() {
    const st = state.status;
    if (!st) return;

    const verPill = document.getElementById('hub-version-pill');
    if (verPill && st.hubVersion) verPill.textContent = `v${st.hubVersion}`;

    const dot = document.getElementById('foundry-dot');
    const txt = document.getElementById('foundry-status-text');
    if (dot && txt) {
        if (st.foundryConnected) {
            dot.className = 'status-dot connected';
            const playersPart = st.playersCount > 0 ? ` • ${t('playersCount', { n: st.playersCount })}` : '';
            txt.textContent = `${t('foundryConnected')}${playersPart}`;
        } else {
            dot.className = 'status-dot';
            txt.textContent = t('foundryWaiting');
        }
    }

    const sel = document.getElementById('lan-url-select');
    const urls = Array.isArray(st.urls) && st.urls.length ? st.urls : [`http://localhost:${st.port || 30001}`];
    if (sel) {
        const prev = state.selectedUrl || sel.value;
        const current = urls.includes(prev) ? prev : urls[0];
        state.selectedUrl = current;

        const existingOpts = Array.from(sel.options).map(o => o.value);
        if (JSON.stringify(existingOpts) !== JSON.stringify(urls)) {
            sel.innerHTML = urls.map(u => `<option value="${escapeHtml(u)}">${escapeHtml(u)}</option>`).join('');
        }
        sel.value = current;
    }

    const logsInfo = document.getElementById('logs-players-info');
    if (logsInfo) {
        logsInfo.textContent = `${st.foundryConnected ? t('foundryConnected') : t('foundryWaiting')} • ${t('playersCount', { n: st.playersCount || 0 })}`;
    }
}

function onUrlChanged() {
    const sel = document.getElementById('lan-url-select');
    if (sel) state.selectedUrl = sel.value;
    updateQrModalUrl();
}

function getBestUrl() {
    return state.selectedUrl || document.getElementById('lan-url-select')?.value || `http://localhost:${state.status?.port || 30001}`;
}

async function copySelectedUrl() {
    const url = getBestUrl();
    if (await copyText(url)) {
        showToast(t('toastLinkCopied', { url }));
    }
}

function updateQrModalUrl() {
    const url = getBestUrl();
    const img = document.getElementById('qr-img');
    const inp = document.getElementById('qr-url-input');
    if (img) img.src = `https://api.qrserver.com/v1/create-qr-code/?size=220x220&margin=10&data=${encodeURIComponent(url)}`;
    if (inp) inp.value = url;
}

function openQrModal() {
    updateQrModalUrl();
    document.getElementById('modal-qr')?.classList.remove('hidden');
}

function closeModal(id) {
    document.getElementById(id)?.classList.add('hidden');
}

function renderCatalog() {
    const data = state.catalogData;
    const grid = document.getElementById('modules-grid');
    const meta = document.getElementById('catalog-meta');
    if (!grid) return;

    if (!data) {
        if (meta) meta.textContent = t('catalogChecking');
        return;
    }

    if (data.patreonUrl) {
        const pl = document.getElementById('patreon-link');
        if (pl) pl.href = data.patreonUrl;
    }
    if (data.hubRepoUrl) {
        const rl = document.getElementById('hub-repo-link');
        if (rl) rl.href = data.hubRepoUrl;
    }

    const banner = document.getElementById('hub-update-banner');
    if (banner) {
        if (data.hubUpdateAvailable && data.hubLatestVersion) {
            document.getElementById('hub-update-text').textContent = t('hubUpdateMsg', {
                latest: data.hubLatestVersion,
                current: data.hubCurrentVersion || state.status?.hubVersion || '1.0.0'
            });
            if (data.hubDownloadUrl) {
                document.getElementById('hub-update-link').href = data.hubDownloadUrl;
            }
            banner.classList.remove('hidden');
        } else {
            banner.classList.add('hidden');
        }
    }

    if (meta) {
        if (state.checking) {
            meta.textContent = t('catalogChecking');
        } else if (data.lastChecked) {
            meta.textContent = data.source === 'remote'
                ? t('catalogSynced', { time: data.lastChecked })
                : t('catalogCached');
        } else {
            meta.textContent = '';
        }
    }

    const modules = Array.isArray(data.modules) ? data.modules : [];
    const foundryConnected = Boolean(state.status?.foundryConnected);
    grid.innerHTML = '';

    modules.forEach(mod => {
        const card = document.createElement('article');
        const hasUpdate = Boolean(mod.updateAvailable);
        card.className = `module-card${hasUpdate ? ' has-update' : ''}`;

        const descObj = mod.description;
        let desc = '';
        if (descObj && typeof descObj === 'object') {
            desc = descObj[state.lang] || descObj.en || descObj.ru || '';
        } else if (typeof descObj === 'string') {
            desc = descObj;
        }

        let statusTagHtml = '';
        const latestVer = mod.latestVersion || mod.version || '';
        if (mod.installed) {
            if (hasUpdate && latestVer) {
                statusTagHtml = `<span class="tag tag-update">${escapeHtml(t('statusUpdate', { cur: mod.installedVersion || '?', lat: latestVer }))}</span>`;
            } else if (!mod.active) {
                statusTagHtml = `<span class="tag tag-inactive">${escapeHtml(t('statusInactive', { v: mod.installedVersion || latestVer }))}</span>`;
            } else {
                statusTagHtml = `<span class="tag tag-ok">${escapeHtml(t('statusUpToDate', { v: mod.installedVersion || latestVer }))}</span>`;
            }
        } else if (foundryConnected) {
            statusTagHtml = `<span class="tag tag-missing">${escapeHtml(t('statusNotInstalled'))}</span>`;
        } else if (latestVer) {
            statusTagHtml = `<span class="tag tag-inactive">${escapeHtml(t('statusLatestOnly', { v: latestVer }))}</span>`;
        }

        const badgeHtml = mod.badge ? `<span class="tag tag-badge">${escapeHtml(mod.badge)}</span>` : '';

        const buttons = [];
        if (mod.manifestUrl) {
            buttons.push(`<button type="button" class="btn btn-subtle-gold" data-copy-manifest="${escapeHtml(mod.manifestUrl)}">${escapeHtml(t('btnManifest'))}</button>`);
        }
        if (mod.marketplaceUrl) {
            buttons.push(`<a href="${escapeHtml(mod.marketplaceUrl)}" target="_blank" rel="noopener noreferrer" class="btn">${escapeHtml(t('btnMarketplace'))}</a>`);
        }
        if (mod.githubUrl) {
            buttons.push(`<a href="${escapeHtml(mod.githubUrl)}" target="_blank" rel="noopener noreferrer" class="btn">${escapeHtml(t('btnGitHub'))}</a>`);
        }

        const actionsHtml = buttons.length
            ? buttons.join('')
            : `<span class="module-pending-note">${escapeHtml(t('linksComingSoon'))}</span>`;

        let launchBarHtml = '';
        if (mod.launchPath) {
            const lblObj = mod.launchLabel;
            let launchText = '';
            if (lblObj && typeof lblObj === 'object') {
                launchText = lblObj[state.lang] || lblObj.en || lblObj.ru || '';
            } else if (typeof lblObj === 'string') {
                launchText = lblObj;
            }
            if (!launchText) launchText = mod.badge ? t('launchCompanionSystem', { system: mod.badge }) : t('launchCompanionDefault');
            launchBarHtml = `
                <a href="${escapeHtml(mod.launchPath)}" target="_blank" rel="noopener noreferrer" class="module-launch-bar">
                    <span class="module-launch-arrow">▶</span>
                    <span>${escapeHtml(launchText)}</span>
                </a>
            `;
        }

        card.innerHTML = `
            <div class="module-body">
                <div class="module-top">
                    <div class="module-title-block">
                        <h3 class="module-name">${escapeHtml(mod.title || mod.id)}</h3>
                        <div class="module-meta">
                            ${badgeHtml}
                            ${statusTagHtml}
                        </div>
                    </div>
                </div>
                <p class="module-desc">${escapeHtml(desc)}</p>
                <div class="module-actions">${actionsHtml}</div>
            </div>
            ${launchBarHtml}
        `;

        card.querySelectorAll('[data-copy-manifest]').forEach(btn => {
            btn.addEventListener('click', async () => {
                const url = btn.getAttribute('data-copy-manifest');
                if (url && await copyText(url)) {
                    showToast(t('toastManifestCopied'));
                }
            });
        });

        grid.appendChild(card);
    });
}

async function fetchStatus() {
    try {
        const res = await fetch('/api/hub/status', { cache: 'no-store' });
        if (!res.ok) return;
        const prevFoundry = state.status?.foundryConnected;
        const prevModCount = state.status?.installedModulesCount;
        state.status = await res.json();
        renderStatus();
        if (prevFoundry !== state.status.foundryConnected || prevModCount !== state.status.installedModulesCount) {
            await fetchCatalog();
        }
    } catch (_) {
        const dot = document.getElementById('foundry-dot');
        if (dot) dot.className = 'status-dot offline';
    }
}

async function fetchCatalog() {
    try {
        const res = await fetch('/api/hub/catalog', { cache: 'no-store' });
        if (!res.ok) return;
        state.catalogData = await res.json();
        renderCatalog();
    } catch (_) {}
}

async function checkUpdates() {
    if (state.checking) return;
    state.checking = true;
    const btn = document.getElementById('btn-refresh');
    btn?.classList.add('spinning');
    renderCatalog();
    try {
        const res = await fetch('/api/hub/check-updates', { method: 'POST' });
        if (res.ok) {
            state.catalogData = await res.json();
            showToast(t('toastUpdatesChecked'));
        } else {
            showToast(t('toastError'));
        }
    } catch (_) {
        showToast(t('toastError'));
    } finally {
        state.checking = false;
        btn?.classList.remove('spinning');
        renderCatalog();
    }
}

async function refreshLogs() {
    try {
        const res = await fetch('/api/hub/logs', { cache: 'no-store' });
        if (!res.ok) return;
        const data = await res.json();
        const box = document.getElementById('log-box');
        if (box) {
            box.textContent = Array.isArray(data.logs) ? data.logs.join('\n') : '';
            box.scrollTop = box.scrollHeight;
        }
    } catch (_) {}
}

async function openLogsModal() {
    document.getElementById('modal-logs')?.classList.remove('hidden');
    await refreshLogs();
}

async function openSettingsModal() {
    try {
        const res = await fetch('/api/hub/settings', { cache: 'no-store' });
        if (res.ok) {
            const s = await res.json();
            document.getElementById('set-port').value = s.port || 30001;
            document.getElementById('set-open-on-start').checked = s.openOnStart !== false;
            const autoRow = document.getElementById('row-autostart');
            if (autoRow) autoRow.style.display = s.supportsAutostart ? '' : 'none';
            document.getElementById('set-autostart').checked = Boolean(s.autostart);
        }
    } catch (_) {}
    document.getElementById('modal-settings')?.classList.remove('hidden');
}

async function saveSettings() {
    const port = Math.max(1024, Math.min(65535, Number.parseInt(document.getElementById('set-port').value, 10) || 30001));
    const openOnStart = Boolean(document.getElementById('set-open-on-start').checked);
    const autostart = Boolean(document.getElementById('set-autostart').checked);
    const oldPort = state.status?.port || 30001;

    try {
        const res = await fetch('/api/hub/settings', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ port, openOnStart, autostart })
        });
        if (!res.ok) {
            showToast(t('toastError'));
            return;
        }
        closeModal('modal-settings');
        if (port !== oldPort) {
            showToast(t('toastPortChanged', { port }));
            setTimeout(() => {
                window.location.href = `http://localhost:${port}/hub`;
            }, 1400);
        } else {
            showToast(t('toastSettingsSaved'));
            await fetchStatus();
        }
    } catch (_) {
        showToast(t('toastError'));
    }
}

async function restartServer() {
    try {
        await fetch('/api/hub/restart', { method: 'POST' });
        showToast(t('toastRestarted'));
        setTimeout(() => {
            fetchStatus();
            refreshLogs();
        }, 1200);
    } catch (_) {
        showToast(t('toastError'));
    }
}

window.addEventListener('keydown', (e) => {
    if (e.key === 'Escape') {
        closeModal('modal-qr');
        closeModal('modal-logs');
        closeModal('modal-settings');
    }
});

window.addEventListener('DOMContentLoaded', async () => {
    applyStaticI18n();
    await fetchStatus();
    await fetchCatalog();
    setInterval(fetchStatus, 3000);
    setInterval(() => {
        if (!document.getElementById('modal-logs')?.classList.contains('hidden')) {
            refreshLogs();
        }
    }, 2500);
});
