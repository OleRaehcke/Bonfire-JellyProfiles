// Fork behavior is pinned by execution, rather than keeping a whole source file
// forever and accidentally blocking its security fixes.
'use strict';
const assert = require('assert');
const vm = require('vm');
const L = require('./_lib');
function store() {
    const data = {};
    return { getItem: key => data[key] || null, setItem: (key, value) => { data[key] = String(value); }, removeItem: key => { delete data[key]; } };
}
const sandbox = {
    console, navigator: { userAgent: 'iPad', language: 'en' },
    localStorage: store(), sessionStorage: store(),
    setTimeout() {}, clearTimeout() {}, setInterval() {}, clearInterval() {},
    location: { hash: '#/home', pathname: '/web/' },
    document: { addEventListener() {}, removeEventListener() {}, getElementById() { return null; },
        querySelector() { return null; }, documentElement: { style: {}, classList: { contains() { return false; } } } },
    ApiClient: { accessToken: () => 'current-token', getCurrentUserId: () => 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa' }
};
sandbox.window = sandbox;
const source = L.readProfiles();
vm.runInNewContext(source.replace('ProfilesPlugin.init();', 'globalThis.plugin = ProfilesPlugin;'), sandbox);
const P = sandbox.plugin;
const MASTER = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa';
P._syncMasterFromProfiles({ profileUserId: MASTER });
assert.strictEqual(P.readMasterState().masterUserId, MASTER, 'the household can be recovered from its list');
assert(!sandbox.localStorage.getItem(P.config.masterStorageKey).includes('token'), 'no master token is stored');
P.writeMasterState('bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb');
P._syncMasterFromProfiles({ profileUserId: MASTER });
assert.strictEqual(P.readMasterState().masterUserId, MASTER, 'the current server list corrects a stale iPad household');

P.attachOverlayInteractions = () => {};
P.fitGateToScreen = () => {};
P.renderProfileCard = () => '<div>card</div>';
const overlay = { innerHTML: '', classList: { add() {}, remove() {} } };
P.renderOverlayContent(overlay, [{ isMaster: true, isBonfire: false, profileUserId: MASTER,
    masterUserId: MASTER, profileName: 'Home', maxSubProfiles: 5 }]);
assert(!overlay.innerHTML.includes('profiles-home-header'), 'our own profile grid has no household heading');

for (const route of ['#/login', '#/selectserver']) {
    P.writeMasterState(MASTER);
    P._sessionSet(P.config.activeSessionKey, 'active');
    P.cachedProfiles = [{ profileName: 'previous account' }];
    sandbox.location.hash = route;
    P._loginScreenCleared = false;
    P.evaluateFloatingBubbleVisibility();
    assert.strictEqual(P.readMasterState(), null, 'sign-in screens forget the previous household');
    assert.strictEqual(P.isProfileSessionActive(), false, 'sign-in screens forget the previous profile');
    assert.strictEqual(P.cachedProfiles.length, 0, 'sign-in screens cannot reuse the previous account list');
}
const css = L.extractCss();
const avatar = /#profiles-floating-bubble\.paper-icon-button-light\s*>\s*\.profiles-header-avatar\s*\{([^}]+)\}/.exec(css);
assert(avatar && /transform:\s*none/.test(avatar[1]), 'the header avatar does not inherit Jellyfin icon scaling');
console.log('iPad household recovery, sign-out cleanup, private session state and fork appearance passed');
