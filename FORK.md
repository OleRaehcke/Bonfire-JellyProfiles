# Fork: OleRaehcke/Bonfire-JellyProfiles

Eigener Fork von [AHouseOfBards/Bonfire-JellyProfiles](https://github.com/AHouseOfBards/Bonfire-JellyProfiles).
Jellyfin installiert und aktualisiert das Plugin ausschließlich aus diesem Fork.

## Zweck und Anforderungen

Festgelegt am 25. November 2026:

[`AGENTS.md`](AGENTS.md) verweist auf diese Anforderungen und gibt sie auch für
künftige Arbeiten am Repository vor.

- Der Jellyfin-Server ist für zwei Personen im eigenen Haushalt bestimmt.
- Der Zugriff erfolgt ausschließlich aus dem internen Netzwerk. Ein öffentlicher
  Internetzugang zum Server ist nicht vorgesehen.
- Aktuelle Clients sind iPhones und ein iPad. Korrekte Anmeldung, Abmeldung und
  Profilwechsel auf diesen Geräten haben Vorrang.
- Ein Smart-Beamer ist eine mögliche spätere Erweiterung. Vorhandene TV-Unterstützung
  erhalten; neue TV-Ansichten sind derzeit keine Voraussetzung.
- Von Upstream werden Sicherheitskorrekturen für die vorhandene Profilfunktion
  gezielt in unserem Code umgesetzt. Ein vollständiger Merge ist nicht das Ziel.
- Keine PIN-Rücksetzung per E-Mail, keine SMTP-Anbindung und keine zusätzlichen
  externen Dienste für die Profilfunktion einführen.
- Nutzungszeiten, zusätzliche Kontenfunktionen, Theme-Editor, Ankündigungen und
  Wartungsmodus gehören nicht zum aktuell beauftragten Umfang.

Der lokale Betrieb ersetzt keine Zugriffsprüfung: PIN-Limits, Kontosperren,
Gerätebeschränkungen sowie Alters- und Bibliotheksrechte müssen auch innerhalb des
Heimnetzes zuverlässig gelten. Gerätekennungen werden vom Client geliefert und sind
kein Ersatz für eine PIN. Einstellungen für LAN-PIN-Ausnahmen nicht automatisch ändern.

## Eigene Anpassungen erhalten

Diese Verhaltensweisen gehören zum Fork und müssen bei Sicherheitsupdates erhalten bleiben:

- Kein „Your Bonfire“-Titel im Profilwähler und kein vergrößert dargestellter Header-Avatar.
- Der Profilknopf funktioniert auch bei ausgeschaltetem Startbildschirm.
- Die regelmäßig laufende Routenprüfung bleibt sparsam.
- Die Haushaltszuordnung wird aus der aktuellen Profilliste wiederhergestellt, auch auf dem iPad.
- Auf dem Anmeldebildschirm werden die vorherige Profil-Sitzung und Haushaltszuordnung
  verworfen; der Profilknopf darf dort nicht erscheinen.
- Veröffentlichungen erfolgen über `fork-release.yml`, `fork-v*` und `fork-manifest.json`.

Git kann einzelne Diffs nicht dauerhaft gegen spätere Änderungen sperren. `assume-unchanged`
und `skip-worktree` sind lokale Index-Hinweise und eignen sich dafür nicht. Ein Merge-Treiber,
der immer unsere ganze Datei behält, würde auch Sicherheitskorrekturen verwerfen.

Stattdessen sichern `tests/js/forkbehavior.js`, `tests/js/mastertoken.js` und
`tests/js/routetick.js` die eigenen Verhaltensweisen ab. In
[`tests/fork-policy.json`](tests/fork-policy.json) stehen die Sicherheitsentscheidungen,
der Prüfstand, die erlaubten direkten Plugin-Pakete und SHA-256-Sperren für geschützte
Dateien. `tests/js/forkpolicy.js` prüft diese Vorgaben in der normalen Testsuite und CI.
Eine beabsichtigte Änderung an einer gesperrten Datei verlangt eine bewusste Aktualisierung
der Prüfsumme; gewöhnliche Sicherheitskorrekturen im Profilcode bleiben möglich.

`tools/upstream-report.js` vergleicht die beobachteten Code- und Build-Bereiche seit der
Prüfbasis. Der tägliche Watcher verwendet diesen Bericht statt eines Merge-Auftrags.
Der erste Durchgang ist als Teilprüfung markiert: Den Prüfstand erst weitersetzen,
wenn die verbleibenden relevanten Änderungen bewertet wurden. Die Sperren sind CI-Regeln,
keine GitHub-Branchesperre und kein Ersatz für Code-Review.

## In Jellyfin einrichten

1. **Dashboard → Plugins → Repositories**: das Original-Repo
   (`ahouseofbards.github.io/...` und ggf. das Beta-Repo) **entfernen**.
   Beide verwenden dieselbe Plugin-GUID – bleibt das Original drin, aktualisiert Jellyfin
   von dort.
2. **＋** und diese URL eintragen:
   ```
   https://raw.githubusercontent.com/OleRaehcke/Bonfire-JellyProfiles/main/fork-manifest.json
   ```
3. **Plugins → Katalog → Bonfire** → neueste Version installieren → Jellyfin neu starten.
   Einstellungen und Profile bleiben erhalten (gleiche GUID, gleiche Konfiguration).

## Aufbau

| Datei | Zweck |
|---|---|
| `fork-manifest.json` | Plugin-Repository für Jellyfin. Wird nur von der Action geschrieben. |
| `.github/workflows/fork-release.yml` | Baut bei Tag `fork-v*`, testet, veröffentlicht Release + Manifest-Eintrag. |
| `.github/workflows/upstream-watch.yml` | Prüft täglich das Original und öffnet ein Issue, wenn es Neues gibt. Merged nie selbst. |
| `manifest.json`, `release.yml` | Gehören dem Original – **nicht anfassen**, damit Merges konfliktfrei bleiben. `release.yml` ist im Fork deaktiviert. |

## Eigene Version veröffentlichen

```bash
git tag -a fork-v1.6.4.2 -m "Was sich geändert hat (wird zum Changelog in Jellyfin)"
git push origin fork-v1.6.4.2      # nie `git push --tags`!
```

Versionsschema: Basis des Originals + vierte Stelle hochzählen
(`1.6.4` → `1.6.4.1`, `1.6.4.2`, …). Ist die Original-Version schon vierstellig
(z. B. `1.6.3.5`), dann `1.6.3.501`, `1.6.3.502`, … Die Action lehnt Versionen ab, die nicht
höher als die letzte veröffentlichte sind, und Tags auf Commits, die nicht auf `main` liegen.

## Updates vom Original übernehmen

Upstream ist eine Quelle für Sicherheitskorrekturen. Neue Funktionen und Infrastruktur
werden nicht automatisch mit übernommen. Der erste gesichtete Stand für diese Prüfung ist
`2b2aca85d9e4e366941a632ffbb5c45f08165bff` (Version 2.1.1); die Basis dieses Forks ist 1.6.4.
Dieser Vermerk bedeutet keine Freigabe aller Änderungen bis 2.1.1.

```bash
git fetch --no-tags upstream main
git log --oneline main..upstream/main          # Hinweise auf neue Korrekturen
git diff main...upstream/main -- Auth Controllers Models Configuration Web
```

Danach die relevanten Sicherheitsprobleme einzeln bewerten, mit einem reproduzierenden
Test absichern und im bestehenden Fork beheben. Keine fremden Release-Workflows,
Assistant-Konfigurationen, E-Mail-Funktionen oder neuen Pakete ungeprüft übernehmen.
Vor einer Veröffentlichung `tests/run.sh` und `tests/run.sh cs10` ausführen.

Die Zahl fehlender Upstream-Commits wächst auch dann weiter, wenn wir dieselbe Korrektur
selbst implementieren: Git vergleicht Commit-Abstammung, nicht gleiches Verhalten.
Deshalb zählen bei diesem Fork die dokumentierten Sicherheitskorrekturen und Tests;
eine hohe Commit-Zahl allein ist weder eine offene Sicherheitslücke noch ein Merge-Auftrag.

Besonders genau hinschauen bei: neuen Netzwerkaufrufen (`HttpClient`, `fetch`, URLs),
Änderungen an `.github/workflows/`, `.claude/` und `tests/run.sh` (läuft in CI und
lokal), sowie Authentifizierung (`Auth/`, `Controllers/`).

Schutzmaßnahmen im lokalen Clone: `upstream` hat keine Push-URL (`DISABLED`) und holt
keine Tags (die Original-Tags `v*` würden sonst beim Push upstreams Release-Workflow
auslösen).
