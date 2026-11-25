// Execute the real form renderers and fetch path. Run against an older profiles.js
// with argv[2] to prove these checks detect lost restrictions.
'use strict';
const assert = require('assert');
const vm = require('vm');
const L = require('./_lib');
const source = L.readProfiles();
const sandbox = {
    console, navigator: { userAgent: 'Mozilla/5.0', languages: ['en'] },
    localStorage: { getItem() { return null; }, setItem() {}, removeItem() {} },
    sessionStorage: { getItem() { return null; }, setItem() {}, removeItem() {} },
    setTimeout() {}, clearTimeout() {}, setInterval() {}, clearInterval() {},
    location: { hash: '', pathname: '/web/' },
    document: {
        addEventListener() {}, removeEventListener() {}, querySelector() { return null; },
        documentElement: { style: {}, classList: { contains() { return false; } } }
    }
};
sandbox.window = sandbox;
sandbox.globalThis = sandbox;
assert(source.includes('ProfilesPlugin.init();'), 'client entry point must be found');
vm.runInNewContext(source.replace('ProfilesPlugin.init();', 'globalThis.plugin = ProfilesPlugin;'), sandbox);
const P = sandbox.plugin;
let passed = 0;
function check(label, predicate) {
    assert(predicate, label);
    passed++;
}

async function main() {
    for (const rating of [0, 13, 18, 21]) {
        const html = P.renderRatingSelect('edit', rating);
        check('saved rating ' + rating + ' remains selected',
            new RegExp('<option value="' + rating + '"[^>]*selected').test(html));
        check('exactly one rating selected', (html.match(/\bselected\b/g) || []).length === 1);
    }
    const devices = [{ deviceId: 'TV-AbC', deviceName: 'TV', client: 'Roku' }];
    check('device selection ignores id case', /value="TV-AbC"[^>]*checked/.test(
        P.renderDeviceDropdown('edit', devices, { allowedDeviceIds: ['tv-abc'] })));
    const failedList = P.renderDeviceDropdown('edit', null, { allowedDeviceIds: ['tv-abc'] });
    check('a failed device list does not advertise unrestricted access',
        !failedList.includes('All Devices Allowed'));

    P.fetchLibraryTags = () => Promise.resolve([]);
    P.fetchAvatarLibrary = () => Promise.resolve([]);
    P.getAuthHeaders = () => ({});
    const api = { getUrl: p => p };
    for (const response of [
        () => Promise.reject(new Error('offline')),
        () => Promise.resolve({ ok: false, json: () => Promise.resolve([]) }),
        () => Promise.resolve({ ok: true, json: () => Promise.resolve({ message: 'error' }) })
    ]) {
        P.clearSharedFormData();
        sandbox.fetch = url => url.includes('/devices') ? response()
            : Promise.resolve({ ok: true, json: () => Promise.resolve([]) });
        const shared = await P.fetchSharedFormData(api, { token: 'token' });
        check('failed or malformed device response is distinct from an empty list', shared.devices === null);
    }
    P.clearSharedFormData();
    sandbox.fetch = () => Promise.resolve({ ok: true, json: () => Promise.resolve([]) });
    const empty = await P.fetchSharedFormData(api, { token: 'token' });
    check('a successfully loaded empty device list remains editable', Array.isArray(empty.devices));
    for (const bad of [{ ok: false, json: () => Promise.resolve([]) },
        { ok: true, json: () => Promise.resolve({ error: 'not a library list' }) }]) {
        P.clearSharedFormData();
        sandbox.fetch = url => Promise.resolve(url.includes('/libraries') ? bad
            : { ok: true, json: () => Promise.resolve([]) });
        let refused = false;
        try { await P.fetchSharedFormData(api, { token: 'token' }); } catch (_) { refused = true; }
        check('failed library requests cannot produce an editable empty list', refused);
    }
    console.log(passed + ' profile guard checks passed');
}
main().catch(error => { console.error(error); process.exitCode = 1; });
