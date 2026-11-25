'use strict';
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

function render(policy, tip, count, files, commits) {
    if (!count) return '';
    const safe = value => String(value).replace(/[`<>\r\n]/g, ' ');
    return [
        'Upstream changes need **manual security review** for this private LAN fork.',
        '',
        `Comparison: \`${policy.review.baseline}\` → \`${tip}\`.`,
        `${count} non-merge commits touch watched areas. This is a review queue, not a count of missing security fixes.`,
        'Reimplemented fixes do not become Git ancestors; never merge just to reduce this count.',
        '',
        'Scope: existing profiles, iPhone/iPad, optional future projector. No email reset, SMTP or new external services.',
        `Review through the inspected 2.1.1 snapshot is ${policy.review.complete ? 'complete' : '**partial**'}. See FORK.md and tests/fork-policy.json.`,
        '',
        '**Recorded decisions**',
        '',
        ...policy.decisions.map(item => `- ${safe(item.action)}: ${safe(item.topic)}`),
        '', '**Changed files in watched areas**', '',
        ...files.slice(0, 100).map(file => '- `' + safe(file) + '`'),
        ...(files.length > 100 ? [`- ${files.length - 100} additional files.`] : []),
        '', '**Latest relevant commits (at most 60)**', '',
        ...commits.map(commit => '- ' + safe(commit)),
        '', 'Review the actual patch and test our implementation. Preserve the fork behavior and release pipeline.', ''
    ].join('\n');
}

function collect(repo, policy, ref) {
    const baseline = policy.review.baseline;
    if (!/^[a-f0-9]{40}$/.test(baseline)) throw new Error('Review baseline must be a full commit hash');
    const git = args => execFileSync('git', args, { cwd: repo, encoding: 'utf8', maxBuffer: 8 * 1024 * 1024 }).trim();
    const tip = git(['rev-parse', '--verify', ref + '^{commit}']);
    git(['merge-base', '--is-ancestor', baseline, tip]);
    const range = baseline + '..' + tip;
    const count = Number(git(['rev-list', '--count', '--no-merges', range, '--', ...policy.watchPaths]));
    const lines = value => value ? value.split('\n') : [];
    const files = lines(git(['diff', '--name-only', baseline, tip, '--', ...policy.watchPaths]));
    // Git itself limits the list: no early-closing consumer and no SIGPIPE.
    const commits = lines(git(['log', '-60', '--no-merges', '--format=%h %ad %s', '--date=short', range, '--', ...policy.watchPaths]));
    return { tip, count, files, commits, body: render(policy, tip, count, files, commits) };
}

if (require.main === module) {
    const repo = path.resolve(__dirname, '..');
    const policy = JSON.parse(fs.readFileSync(path.join(repo, 'tests/fork-policy.json'), 'utf8'));
    const report = collect(repo, policy, process.argv[2] || 'upstream/main');
    fs.writeFileSync(process.argv[3] || path.join(repo, 'body.md'), report.body);
    console.log(JSON.stringify({ tip: report.tip, relevantCommits: report.count, files: report.files.length }));
}
module.exports = { render, collect };
