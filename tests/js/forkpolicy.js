'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const L = require('./_lib');
const policy = JSON.parse(fs.readFileSync(path.join(L.ROOT, 'tests/fork-policy.json'), 'utf8'));
for (const [file, expected] of Object.entries(policy.protectedFiles)) {
    const actual = crypto.createHash('sha256').update(fs.readFileSync(path.join(L.ROOT, file))).digest('hex');
    assert.strictEqual(actual, expected, file + ' is protected; review the change and explicitly update fork-policy.json');
}
const project = fs.readFileSync(path.join(L.ROOT, 'Jellyfin.Profiles.csproj'), 'utf8');
const packages = Object.fromEntries(Array.from(project.matchAll(/<PackageReference\s+Include="([^"]+)"\s+Version="([^"]+)"/g), match => [match[1], match[2]]));
assert.deepStrictEqual(packages, policy.pluginPackages, 'new or changed packages require an explicit security decision');
for (const item of policy.decisions) {
    assert(['reimplemented', 'excluded'].includes(item.action), 'every decision has a disposition');
    for (const file of item.tests || []) assert(fs.existsSync(path.join(L.ROOT, file)), 'missing regression test: ' + file);
}
const forkManifest = JSON.parse(fs.readFileSync(path.join(L.ROOT, 'fork-manifest.json'), 'utf8'));
for (const version of forkManifest[0].versions) {
    assert(version.sourceUrl.startsWith('https://github.com/OleRaehcke/Bonfire-JellyProfiles/releases/download/fork-v'),
        'the fork must install its own releases');
}
assert(!fs.existsSync(path.join(L.ROOT, 'Mail')), 'SMTP/email reset are outside the agreed scope');
const { render } = require('../../tools/upstream-report');
const commits = Array.from({ length: 60 }, (_, i) => 'abc' + i + ' change');
const report = render(policy, 'a'.repeat(40), 1179, ['Auth/PinHasher.cs'], commits);
assert(report.includes('**partial**') && report.includes('not a count of missing security fixes'), 'unreviewed work must remain visible');
assert.strictEqual((report.match(/^- abc/gm) || []).length, 60, 'a long history has a bounded report');
assert.strictEqual(render(policy, 'a'.repeat(40), 0, [], []), '', 'no changes need no issue');
assert(!render(policy, 'a'.repeat(40), 1, ['`<img>'], ['a\n<script>']).includes('<script>'), 'upstream text is rendered as text');
console.log('Fork file locks, dependency policy, release origin and upstream reports passed');
