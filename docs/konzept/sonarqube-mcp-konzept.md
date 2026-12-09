# SonarQube MCP Server – Konzept

> Quelle: Claude Doc «SonarQube MCP Server – Konzept» (Stand 2026-12-08). Diese Datei ist die Repo-Kopie; die Specs unter `openspec/` sind verbindlich.

2026-12-08 · Thorsten Rosin

## Ziel und Abgrenzung

Der Server liefert SonarQube-Findings pro Projekt an KI-Agenten: erst als Zahlen, auf Wunsch einzeln mit Code und Beschreibung. Phase 1 liest nur, schnell und mit minimaler Datenlast. Phase 2 ergänzt Kommentieren und Status setzen, einzeln und im Bulk.

- **Zweck:** Auswertung der Findings aller Projekte nach Severity und Kategorie, danach gezieltes Nachschauen einzelner Findings.
- **Basis:** Architektur, Stack, Pipelines, Doku und Vorgehen des AzDO MCP Servers werden übernommen.
- **Nicht in Version 1:** Dependency Risks, Portfolios und Applications.

**Verhältnis zum offiziellen Server:** SonarSource bietet einen eigenen SonarQube MCP Server (Source-Available-Lizenz, Betrieb per Docker). Er deckt Issues, Quality Gates, Hotspots und Coverage ab. Eigenentwicklung lohnt sich wegen der schlanken Stufen-Abfrage, der Matrix pro Projekt, der Tray-Verwaltung ohne Docker und ohne Admin-Rechte und des einheitlichen Deployments wie bei den anderen eigenen MCP-Servern.

## Fachliches Modell

Findings hängen immer an einem Projekt. Portfolios und Applications fassen nur Projekte zusammen und sind für Version 1 nicht nötig. Ausgewertet wird auf zwei festen Achsen: Severity und Kategorie. Beide sind in SonarQube vorgegeben und nicht frei konfigurierbar. Im Quality Profile lässt sich nur ändern, welche Severity eine Regel bekommt.

Welche Werte SonarQube liefert, hängt von der Server-Version ab. Der Server fragt die Version beim Start ab und arbeitet intern immer mit einem einheitlichen Modell.

| SonarQube-Version | Severities | Kategorien |
|---|---|---|
| ab 10.8 (neues Modell, Blocker und Info neu) | Blocker, High, Medium, Low, Info | Security, Reliability, Maintainability |
| 10.2 bis 10.7 | High, Medium, Low | Security, Reliability, Maintainability |
| bis 10.1 (Legacy-Modell) | Blocker, Critical, Major, Minor, Info | Vulnerability, Bug, Code Smell |

**Einheitliches Modell im Server:** Kategorien heissen immer Security, Reliability, Maintainability (Vulnerability → Security, Bug → Reliability, Code Smell → Maintainability). Severities werden so ausgegeben, wie der Server sie liefert, zusammen mit dem Feld `severityModel` (`mqr` oder `legacy`). Eine Umrechnung zwischen den Modellen gibt es nicht, weil sie nicht verlustfrei ist.

**Nicht in Version 1, vorgemerkt:**

- Security Hotspots: eigene Art, nicht in den drei Kategorien enthalten.
- Dependency Risks: eigene Abfrage, nur mit Advanced Security. Gleiche Severities, Qualität Security oder Maintainability, Typ direkt oder transitiv, Risikoart Vulnerability, Malicious Package oder Prohibited License.

Die Versionsgrenzen sind am Quellcode der SonarQube-Web-API geprüft (Stand Dezember 2026, siehe Quellen).

## MCP-Tools

Der Server bietet fünf lesende Tools (Phase 1) und zwei schreibende (Phase 2), die das Zusammensuchen selbst übernehmen: ein Aufruf liefert jeweils eine fertige, aufbereitete Antwort. Die KI muss nie selbst über Projekte iterieren oder Code und Regeltext einzeln nachladen. Jedes Tool lässt sich wie beim AzDO MCP auf Allowed, Ask oder Blocked stellen.

| Tool | Wofür | Eingabe | Rückgabe |
|---|---|---|---|
| `sonar_overview` | Übersicht über alle oder ausgewählte Projekte | instance?, projects? (Liste oder Suchtext), branch? | Pro Projekt die Matrix Severity × Kategorie mit Summen und Analysedatum, dazu die Gesamtmatrix über alle Projekte. Der Server holt Projektliste und Matrizen intern, parallel und aus dem Cache |
| `sonar_findings_by_rule` | Findings nach Art des Mangels gruppiert | projects?, category?, severity? (beides mehrfach wählbar), branch? | Pro Regel: Regel-Key, Name, Kategorie, Severity, Anzahl gesamt und pro Projekt, Anzahl betroffener Dateien. Sortiert nach Severity und Anzahl. Nur Zahlen, keine einzelnen Findings |
| `sonar_analyze_rule` | Bulk-Analyse aller Findings einer Regel | ruleKey, projects?, severity?, contextLines? (Standard 5), page? | Regelbeschreibung einmal am Anfang, dann die Findings als Paket: Projekt, Datei, Zeile, Meldung, Codeausschnitt. Findings in derselben Datei sind zusammengefasst. Seitenweise mit festem Grössenbudget, mit Angabe, wie viele noch folgen |
| `sonar_get_finding` | Einzelnes Finding im Detail | findingKey, contextLines? (max. 50) | Finding mit grösserem Codeausschnitt, Regelbeschreibung, Status, Kommentaren, Änderungsverlauf |

**Regeln für alle Tools:**

- Antworten als kompaktes JSON ohne Leerfelder, Feldnamen auf Englisch, plus eine einzeilige Zusammenfassung am Anfang (z. B. «42 open findings in 3 rules, 12 files»).
- Tool-Beschreibungen sagen der KI, welches Tool wann passt und in welcher Reihenfolge.
- Ohne `projects` gilt: alle Projekte, auf die das Token Zugriff hat. Ohne `branch`: Hauptbranch. Standard sind offene Findings.
- Fehlermeldungen sagen, was zu tun ist (z. B. «Token für Instanz X fehlt, im Manager hinterlegen»).
- Ein Projekt ohne Analyse erscheint mit Hinweis statt Fehler.

**Tools nur, wenn die Instanz sie kann:** Beim Verbindungstest und bei jedem Start erkennt der Server Version und Edition jeder Instanz (api/server/version, api/navigation/global) und legt pro Instanz fest, welche Tools, Parameter und Werte es gibt. Das funktioniert wie die gefilterte Tool-Liste beim AzDO MCP:

| Funktion | Voraussetzung | Ohne Voraussetzung |
|---|---|---|
| Severities Blocker bis Info | ab 10.8 | Werte des älteren Modells, Feld severityModel sagt welches |
| sonar_set_status mit accept (Phase 2) | ab 10.4 | Übergang wontfix, im Tool-Schema so benannt |
| groupBy und scope = application (Phase 3) | ab Developer Edition | Wert fehlt im Schema |
| sonar_structure mit Portfolios, groupBy und scope = portfolio (Phase 3) | Enterprise Edition | Wert fehlt im Schema; ohne Applications und Portfolios zeigt sonar_structure nur Tags |
| Dependency Risks (später) | Enterprise mit Advanced Security; erkannt beim Verbindungstest durch einen lesenden Testaufruf an die Dependency-Risk-Schnittstelle (Endpunkt in der Umsetzung gegen die Instanz prüfen) | Tool fehlt |

- Ein Tool oder Wert, den keine Instanz unterstützt, fehlt in tools/list. Unterstützen ihn nur einige Instanzen, nennt die Tool-Beschreibung die übrigen.
- Ein Aufruf gegen eine Instanz ohne die Funktion liefert einen klaren Fehler, z. B. «Portfolios need Enterprise Edition (instance TEST is Developer)», und geht nicht an SonarQube.
- Ändert sich Version oder Edition (Update der Instanz), meldet der Server die neue Tool-Liste mit notifications/tools/list_changed.
- Der Manager zeigt pro Instanz Version, Edition und die daraus freigeschalteten Funktionen.

**Ohne Konfigurieren (wie Polarion MCP):** Einrichten heisst nur URL und Token eingeben. Version, Edition, Fähigkeiten, Projekte und Branches erkennt der Server selbst. Neue Projekte erscheinen automatisch mit den Standard-Freigaben; Einstellungen im Manager sind nur für Ausnahmen nötig, nie für den Start.

**Branches und Pull Requests (Phase 1):** SonarQube analysiert jeden Branch und jeden Pull Request getrennt; Findings gehören immer zu Projekt plus Branch.

| Was | Wie |
|---|---|
| Neues Tool `sonar_list_branches` | Pro Projekt (oder für alle): Anzahl Branches, Hauptbranch, je Branch Name, letzte Analyse, Quality-Gate-Status, ob er vor dem automatischen Löschen geschützt ist; mit `includePullRequests` auch offene Pull Requests mit Quell- und Zielbranch. api/project_branches/list liefert pro Branch Name, Hauptbranch ja/nein, Typ, letzte Analyse, Quality-Gate-Status und Schutz vor Löschen (geprüft, gilt auch für Applications); Pull Requests über api/project_pull_requests/list (in der Umsetzung bestätigen). Ein Aufruf pro Projekt, parallel |
| Parameter `branch` oder `pullRequest` | In allen lesenden Tools (und in Phase 2 in den schreibenden); ohne Angabe gilt der Hauptbranch. Die Antwort nennt immer, welcher Branch ausgewertet wurde |
| `sonar_overview` mit `branches` | main (Standard), all oder eine Liste von Namen. Bei all kommt pro Projekt die Matrix je Branch, dazu die Anzahl Branches. Obergrenze 20 Branches pro Projekt (einstellbar), die neuesten zuerst |
| Unbekannter Branch | Fehler mit der Liste der vorhandenen Branches des Projekts |

Nicht-Hauptbranches und Pull Requests löscht SonarQube nach einer einstellbaren Zeit ohne Analyse (die Dauer ist eine Einstellung der Instanz); `sonar_list_branches` zeigt deshalb das Datum der letzten Analyse.

**Prüffall für das Konzept: gleichartige Findings im Bulk bewerten.** Ziel ist, alle Findings einer Art (z. B. SQL-Injection-Risiko) zusammen mit ihrer Stelle im Code von der KI bewerten zu lassen, mit möglichst wenig Aufrufen.

1. `sonar_overview`: wo liegen die kritischen Zellen (z. B. Security × Blocker über alle Projekte)? Ein Aufruf.
2. `sonar_findings_by_rule` mit category=Security, severity=Blocker,High: welche Arten von Mängeln sind das, wie viele je Art? Ein Aufruf.
3. `sonar_analyze_rule` für eine Regel: Regelbeschreibung einmal, alle Fundstellen mit Code. Ein Aufruf pro Seite, typisch 1 bis 3 Seiten.
4. Die KI bewertet die Fundstellen gemeinsam (echtes Problem, akzeptabel, False Positive). `sonar_get_finding` nur bei Bedarf für mehr Kontext.

Für eine Regel mit 40 Fundstellen sind das rund 4 Aufrufe statt über 100 bei einzelnen Abfragen.

1. Für jeden erkannten Cluster: `sonar_set_status` (oder nur `sonar_comment`) mit Begründung, z. B. «Accepted: test code only, no production path». Ein Vorschau-Aufruf, eine Freigabe im Manager, ein Ausführungsaufruf.

### Schreiben, einzeln und im Bulk (Phase 2)

Zwei schreibende Tools: `sonar_comment` kommentiert, `sonar_set_status` setzt Accepted, False Positive oder Reopen, immer mit Begründung als Kommentar. Beide nehmen ein einzelnes Finding oder einen ganzen Cluster. Die Freigabe richtet sich nach dem Modus des Tools (siehe Freigaben und Guardrails).

| Feld | Inhalt |
|---|---|
| Auswahl | Genau eins von: `findingKey` (einzeln), `findingKeys` (Liste) oder Filter wie bei `sonar_analyze_rule` (ruleKey, projects, severity) |
| Aktion | nur `sonar_set_status`: accept, false_positive, reopen |
| Kommentar | Pflicht bei `sonar_set_status`; gespeichert mit Präfix «[AI-assisted review]» |
| dryRun | Bei mehr als einem Finding Standard true: liefert Anzahl, Projekte, die ersten 10 Findings und eine Vorschau-ID, ändert nichts. Bei einem einzelnen Finding entfällt die Vorschau |
| Ausführen | Mit Vorschau-ID (Bulk) oder direkt (einzeln); im Modus Ask erst nach Allow im Freigabe-Fenster |
| SonarQube-Aufruf | Einzeln `api/issues/add_comment` bzw. `api/issues/do_transition`; Bulk `api/issues/bulk_change` mit Kommentar und Übergang in einem Aufruf, Pakete zu höchstens 500 |
| Antwort | Pro Finding erfolgreich, übersprungen (z. B. Übergang nicht erlaubt) oder fehlgeschlagen; Auftrags-ID für das Protokoll |

Die Übergangsnamen (`accept` ab SonarQube 10.4, vorher `wontfix`, dazu `falsepositive`, `reopen`) werden beim Verbindungstest gegen die Instanz geprüft.

### Freigaben und Guardrails (Äquivalent zu AzDO MCP)

Die Sicherheitsmechanismen sind die des AzDO MCP Servers (Specs tool-permissions, approval-flow, audit-log, connections im Repo trosinde/AzDO-mcp) und gelten für jedes Tool, lesend wie schreibend. SonarQube-Instanz entspricht dort der Connection, SonarQube-Projekt dem Projekt.

**Modi:** Allowed (läuft sofort), Ask (Freigabe-Fenster), Blocked (abgelehnt, global gesperrt auch nicht in der Tool-Liste).

**Ebenen:** Group, Tool, Instance, Project; auf Instance und Project jeweils pro Gruppe oder pro Tool. Es gilt die tiefste Ebene mit einem Wert, in dieser Reihenfolge: Project+Tool, Project+Group, Instance+Tool, Instance+Group, Tool, Group, Default. Eine Gruppe, die in einer gespeicherten Konfiguration noch fehlt, bekommt ihren Standard.

| Gruppe | Tools | Standard |
|---|---|---|
| System | sonar_list_instances, ping | Immer Allowed, nicht einstellbar |
| Overview | sonar_overview, sonar_list_branches | Allowed |
| Findings | sonar_findings_by_rule, sonar_analyze_rule, sonar_get_finding | Allowed |
| Comments | sonar_comment | Blocked |
| Status | sonar_set_status | Blocked |

**E****ffektiver Modus:** der restriktivste Wert aus Hierarchie, effektivem Recht und Sichtbarkeit (Blocked > Ask > Allowed). Ein Modus kann Rechte nur einschränken, nie erweitern.

- **Schreiben aktiv einschalten:** Comments und Status stehen ab Werk auf Blocked; Schreiben wird wie beim AzDO MCP pro Gruppe, Instanz oder Projekt mit Allowed oder Ask eingeschaltet. Einen separaten Schreibschalter gibt es nicht.
- **Effektive Rechte pro Projekt:** Read (Browse) und Write (Administer Issues) mit Werten yes, no, n/a, ?. Read = no blockt alle Tools des Projekts. Kommentieren braucht laut API nur Browse; Write = no blockt deshalb nur Status, denn accept, falsepositive und wontfix verlangen Administer Issues. n/a und ? schränken nicht ein, SonarQube entscheidet. Prüfung beim Verbindungstest; für Write über die erlaubten Übergänge, die SonarQube pro Finding mitliefert.
- **Sichtbarkeit:** ein als nicht sichtbar markiertes Projekt lehnt jeden Aufruf mit «no access» ab und fehlt in den Server-Instructions.
- **Gefilterte Tool-Liste:** Tools, die für alle Projekte Blocked sind, fehlen in tools/list; teilweise gesperrte Tools nennen in ihrer Beschreibung die Projekte, in denen sie nicht gehen. Jede Änderung löst notifications/tools/list_changed aus.
- **Blockierter Aufruf:** Fehler «Tool blocked», Protokolleintrag mit Ergebnis blocked, nichts geht an SonarQube.

**Freigabe-Ablauf (approval-flow):**

- Server und Manager sprechen über eine Named Pipe mit der SID im Namen, ACL nur für den aktuellen Benutzer; kein Netzwerk-Port.
- Bei Ask schickt der Server dem Manager Client-Name, Tool, Instanz, Projekt(e) und eine kurze Zusammenfassung und wartet. Beispiel: «Claude Code wants to accept 23 findings in SHOP», mit Regel, Anzahl, Projekten und den ersten 10 Findings. Der Kommentartext erscheint nur im Freigabe-Fenster, nie im Protokoll.
- Allow führt aus, Deny liefert «Denied by the user». Während des Wartens zeigt das Protokoll «waiting for approval».
- Ohne Antwort nach 2 Minuten: abgelehnt mit «No answer – denied», die Anfrage verschwindet.
- Manager läuft nicht: Ask wird sofort abgelehnt («SonarQube MCP Manager not running – approval not possible»), Allowed läuft weiter.
- Jede Server-Instanz meldet sich beim Manager an (Client, PID, Start, letzter Aufruf), auch wenn der Manager später startet.
- Stop, Resume, Restart im Manager: pausiert alle Instanzen («Paused by the user»), setzt fort oder lädt die Konfiguration neu.

**Protokoll (audit-log):** jeder Aufruf mit Zeit, Client, Tool, Instanz, Projekt, Dauer, Anzahl Findings und Ergebnis (OK, Fehler, denied, blocked, waiting for approval); eine Datei pro Tag unter %LOCALAPPDATA%\SonarMcpData\logs; keine Tokens, keine Kommentartexte, kein Code; Finding-Keys erlaubt; Aufbewahrung 30 Tage; CSV-Export der gefilterten Einträge.

**Zusätzlich für SonarQube:** höchstens 1000 Findings pro Schreibauftrag (einstellbar), freigegeben wird der ganze Auftrag; «Undo» im Protokoll setzt einen Statusauftrag mit Reopen zurück, wieder mit Freigabe. Schutz vor Überschreiben: pro Finding wird der gelesene Stand (updateDate) mitgegeben; hat es sich seither geändert, wird es übersprungen und gemeldet.

## Performance und Datenlast

Die Matrix eines Projekts kostet drei kleine Aufrufe ohne ein einziges übertragenes Finding. Code und Regeltexte werden nur für einzelne Findings geholt, Regeltexte nur einmal.

| Massnahme | Wirkung |
|---|---|
| Matrix über Facetten mit `ps=1` | Nur Zahlen, keine Findings im Netz |
| Drei Kategorie-Aufrufe parallel | Matrix-Antwortzeit = ein Aufruf |
| Gruppierung nach Regel über die Facette rules mit ps=1 | Übersicht der Mangelarten in einem Aufruf, ohne Findings im Netz |
| Felder abspecken (`additionalFields` leer, nur benötigte Felder ins JSON) | Antworten bleiben im KI-Kontext klein |
| Code nur in sonar_analyze_rule und sonar_get_finding, nur Zeilen um das Finding; ein Abruf pro Datei für alle Findings darin; Regeltext einmal pro Antwort | Bulk-Analyse ohne doppelte Daten; festes Grössenbudget pro Seite (Vorschlag 60 000 Zeichen) |
| Regel-Cache als Datei, gemeinsam für alle KI-Sitzungen, Lebensdauer 24 h, auf Platte in `%LOCALAPPDATA%` | Regelbeschreibung meist ohne Netzaufruf |
| Projektliste und Matrix 5 min im Speicher | Wiederholte Fragen in einer Auswertung ohne Netzaufruf |
| Ein `HttpClient` pro Instanz, Keep-Alive, gzip, höchstens 4 parallele Aufrufe pro Instanz | Schnell, ohne SonarQube zu überlasten |
| Timeout 30 s pro Aufruf, ein Wiederholversuch bei 429/503 mit Wartezeit | Kein Hängen der KI-Sitzung |

**Zielwerte (Vorschlag, nach Change 2 mit echter Instanz prüfen):** Übersicht über 100 Projekte unter 30 s (aus dem Cache unter 1 s), Gruppierung nach Regel unter 2 s, eine Seite Bulk-Analyse unter 5 s, Bulk-Kommentar für 100 Findings unter 5 s.

**Grenze von SonarQube:** Die Issue-Suche liefert höchstens 10 000 Treffer pro Abfrage und höchstens 500 pro Seite (geprüft). Durch die Pflichtfilter ist das kaum relevant; wird die Grenze erreicht, sagt die Antwort es ausdrücklich. Der Integrationstest prüft das Verhalten an der Grenze.

## Architektur und Technologie-Stack

Der Server übernimmt Stack und Prozessaufteilung von AzDO MCP v2 eins zu eins. Jede KI-Sitzung startet ihre eigene Server-Instanz, die direkt mit SonarQube spricht. Der Manager im Tray verwaltet Instanzen, Tokens und Rechte, zeigt Freigabe-Fenster und das Protokoll; Server und Manager lesen dieselben Konfigurationsdateien und sprechen über eine Named Pipe. Produktname in Code und Pfaden: `SonarMcp`.

*(Diagramm im Original-Dokument: Architektur · Clients, Adapter, Manager, SonarQube)*

Jede KI-Sitzung hat ihre eigene Server-Instanz; der Manager entscheidet über Freigaben und führt das Protokoll, Tokens liegen verschlüsselt in der gemeinsamen Konfiguration.

| Thema | Wahl | Verworfen, Grund |
|---|---|---|
| Laufzeit | .NET 10 LTS, self-contained, win-x64 | Framework-abhängig: Runtime-Installation nötig |
| Plattform | Nur Windows | Linux, Web-UI: wie bei AzDO verworfen |
| Oberfläche | WPF, MVVM mit CommunityToolkit.Mvvm, Tray mit H.NotifyIcon.Wpf | WinForms |
| MCP | Offizielles C#-SDK `ModelContextProtocol`, Transport stdio | Eigenbau |
| Prozesse | `sonar-mcp.exe --stdio pro KI-Sitzung (MCP, SonarQube-Aufrufe, Rechteprüfung); SonarMcp.Manager.exe (Tray, Einstellungen, Freigaben, Protokoll). Lesende Tools im Modus Allowed laufen auch ohne Manager` | Alle Aufrufe über den Manager: abweichend vom AzDO MCP, Manager wäre Pflicht |
| Verbindung Adapter zu Manager | Named Pipe, Zugriff nur für die SID des angemeldeten Benutzers | TCP auf localhost: jeder lokale Prozess kann verbinden |
| SonarQube-Zugriff | Typisierter Client auf die Web-API, `HttpClient` pro Instanz, System.Text.Json mit Source Generator | Offizieller SonarQube MCP Server als Unterbau: Docker nötig, Source-Available-Lizenz |
| Cache | Regeltexte als Datei-Cache für alle Instanzen gemeinsam, Projekte und Matrix im Speicher der Server-Instanz | – |
| Logging | Microsoft.Extensions.Logging, Datei-Log mit Rotation in `%LOCALAPPDATA%\SonarMcp``Data``\logs` | Konsole: stdout ist der MCP-Kanal |
| Installation | Velopack-Setup pro Benutzer nach `%LOCALAPPDATA%\SonarMcp`, Updates, dazu ein portables ZIP | MSIX, PowerShell-Skripte |
| Autostart | HKCU-Run, im Manager schaltbar | Geplanter Task |
| Sprache | Oberfläche, Meldungen, Handbuch, Specs und Code auf Englisch | Zweite Sprache (wie bei AzDO entschieden) |
| Tests | xUnit; Core-Tests unter Linux, gegen aufgezeichnete SonarQube-Antworten; Integrationstest gegen SonarQube Community Build im Container | – |

Offen: ein gemeinsamer Manager für AzDO, Intranet und SonarQube statt drei Tray-Icons (siehe offene Punkte).

## Verwaltungs-UI (Briefing für das UI-Design)

Der SonarQube MCP Manager bekommt die Optik des AzDO MCP Managers: Tray-Icon plus ein WPF-Fenster mit Navigation links. Sechs Seiten wie beim AzDO MCP Manager; die Vorlage entsteht als eigenes Design-Proposal vor Change 4, Screenshots im Handbuch kommen aus der echten App.

**Verbindliche UI-Vorlage:** [SonarQube MCP Manager – UI Proposal](https://claude.ai/artifact/YFsB2EW3AbBDdxijPkuvJq) mit neun Artboards: Overview, Instances & tokens, Projects mit Severity-Matrix und Branches, Tools & permissions, MCP clients, Log, Tray-Menü mit Freigabe-Fenster, Logo und Tray-Icon-Zustände, Installation und Ersteinrichtung.

| Seite | Inhalt | Aktionen |
|---|---|---|
| Overview | Status des Managers, Anzahl aktive KI-Sitzungen, Instanzen mit Verbindungsstatus (grün/gelb/rot), letzte Fehler | Manager neu starten, Log-Ordner öffnen |
| Instances & Tokens | Liste der SonarQube-Instanzen: Name, URL, erkannte Version, Severity-Modell, Token-Ablaufdatum | Instanz hinzufügen, Token setzen/ersetzen (Eingabe maskiert), Verbindung testen, entfernen |
| Projects | Projekte einer Instanz mit der Matrix als Ampel-Heatmap (Kontrolle, ob der Server richtig zählt) | Aktualisieren, Projekt in SonarQube im Browser öffnen |
| MCP Clients | Fertige Konfigurationszeilen für Claude Code, VS Code/Copilot, OpenCode (WSL) | Kopieren, direkt in die Client-Konfiguration schreiben |
| Activity Log | Letzte Tool-Aufrufe und Schreibaufträge: Zeit, Tool, Projekt, Dauer, Cache-Treffer, Anzahl geänderter Findings, Fehler | Filtern, Cache leeren, Schreibauftrag rückgängig machen |

**Dazu die Seite Tools & Permissions** (wie beim AzDO MCP Manager): Baum Group → Tool → Instance → Project, pro Zeile ein Schalter Allowed / Ask / Blocked, geerbte Werte blass, Ausnahmen markiert. Daneben pro Projekt die Ampel der effektiven Rechte (Grün = Schreiben, Gelb = nur Lesen, Rot = kein Zugriff). Fussnoten erklären Modi und Ampel.

**Dazu auf Overview:** Stop, Resume und Restart für alle Server-Instanzen sowie die Liste der aktiven KI-Sitzungen. **Auf Instances & Tokens:** Verbindungstest mit Ergebnis Read und Write pro Projekt und «Neu einlesen» für neue Projekte; neue Projekte erben den Modus der Instanz, Schreiben bleibt also aus, bis es eingeschaltet wird.

**Freigabe-Fenster:** Titel «<Client> wants to <Aktion> <Anzahl> findings in <Projekt>», darunter Regel, Projekte, Kommentartext, die ersten 10 Findings, Buttons Allow und Deny, Restzeit bis zur automatischen Ablehnung.

**Tray-Menü:** Fenster öffnen, Status pro Instanz, Autostart an/aus, Beenden. Tray-Icon zeigt rot, wenn eine Instanz nicht erreichbar ist oder ein Token in weniger als 7 Tagen abläuft.

**Vorgaben für das Design:**

- Ampelfarben echt Rot, Gelb, Grün; Severities in fester Reihenfolge Blocker → Info.
- Hell- und Dunkelmodus nach Windows-Einstellung.
- Kein Token im Klartext sichtbar, auch nicht im Log.
- Alle Texte Englisch.

## Sicherheit und Token-Handling

Tokens liegen nur verschlüsselt für den angemeldeten Windows-Benutzer auf der Platte, wie die PATs beim AzDO MCP. Die KI und die Client-Konfiguration sehen nie ein Token.

- **Ablage:** `Instanzen und Rechte in %LOCALAPPDATA%\SonarMcpData\ ohne Secrets, Tokens getrennt mit DPAPI (CurrentUser). Ein gespeichertes Token ist nicht mehr anzeigbar, nur ersetzbar; Ablaufdatum mit Ampel (grün, gelb in der Vorwarnzeit, rot nach Ablauf oder 401)`.
- **Token-Art:** SonarQube User Token mit Browse auf die gewünschten Projekte, für Status setzen zusätzlich Administer Issues (Kommentieren reicht Browse). Empfehlung im Handbuch: eigenes Token nur für den MCP-Server, mit Ablaufdatum.
- **Übertragung:** nur HTTPS; HTTP nur nach ausdrücklicher Bestätigung pro Instanz (z. B. Testserver). Firmen-Zertifikate aus dem Windows-Zertifikatsspeicher werden akzeptiert.
- **Pipe:** Zugriff nur für die SID des angemeldeten Benutzers.
- **Lesen und Schreiben getrennt****:** Lesende Tools rufen nur GET-Endpunkte auf. Schreibende Endpunkte (add_comment, do_transition, bulk_change) ruft nur der Code von sonar_comment und sonar_set_status auf; ein Test prüft, dass kein anderer Code schreibt.
- **Logs:** Token, Authorization-Header und Codeausschnitte werden nie geloggt; Projekt-Keys und Dauer schon.
- **Lizenzen:** keine Abhängigkeit unter GPL oder AGPL; der offizielle SonarQube MCP Server wird nicht eingebunden.

## Build, Release und Deployment

**Ziel-Repo:** [github.com/trosinde/SonarQube-mcp](https://github.com/trosinde/SonarQube-mcp) (`git clone https://github.com/trosinde/SonarQube-mcp.git`). Code, OpenSpec, Doku, Workflows und Releases liegen dort; Umsetzung mit Claude Code.

Pipelines, Release-Ablauf und Repo-Absicherung entsprechen dem Stand von AzDO MCP v2 und App Launcher. Eingerichtet wird das Repo mit dem Skill «dotnet deployment».

| Workflow | Auslöser | Inhalt |
|---|---|---|
| `ci.yml` | Push und Pull Request | Build, Core-Tests unter Linux, Windows-Tests, `openspec validate --all`, Lizenzprüfung |
| `integration.yml` | Nachts und manuell | SonarQube Community Build im Container, Testprojekt analysieren, alle Tools dagegen prüfen |
| `release.yml` | Tag `v*` | Self-contained Build win-x64, Signieren, Velopack-Paket, portables ZIP, Handbuch als PDF, GitHub Release mit Notizen |

**Release-Ausgabe:** Velopack-Setup, Update-Feed, portables ZIP, Handbuch (PDF), Prüfsummen.

**Signieren:** mit einem eigenen, neu angelegten selbstsignierten Zertifikat (siehe «Neues Signier-Zertifikat»). Eine Freigabe-Umgebung vor dem Signieren und die README-Versionsprüfung werden wie dort vorerst nicht übernommen.

**Repo-Absicherung:** wie AzDO-mcp, siehe «Übergabe an Claude Code und Repo-Einrichtung».

**Installation beim Nutzer:** Setup ohne Admin-Rechte, Updates über Velopack aus GitHub Releases, Warnung vor dem Update, weil laufende Adapter kurz getrennt werden.

## Dokumentation

Drei Dokumente, alle Englisch, alle im Repo gepflegt und mit jedem Release aktualisiert.

| Dokument | Für wen | Inhalt |
|---|---|---|
| `README.md` | Nutzer:innen, aus Nutzersicht nach dem Muster von Annota | Was der Server kann, Installation, Token anlegen, Client einbinden, Beispiel-Prompts, Screenshots |
| Handbuch (`docs/manual/`, als PDF im Release) | Nutzer:innen | Alle Manager-Seiten mit Screenshots der echten App, alle Tools mit Beispielen, Fehlerbilder und Lösung, Grenzen je SonarQube-Version |
| `docs/developer.md` + `openspec/` | Entwicklung | Architektur, Build, Tests, Release-Ablauf; die Specs sind die verbindliche Beschreibung |

Beispiel-Prompts im README: «Show the severity matrix for all projects», «List the blocker security findings in project X», «Explain finding Y and show the code».

## Umsetzung mit OpenSpec

Die Umsetzung läuft spec-driven mit OpenSpec in fünf Changes, umgesetzt mit Claude Code. Nach Change 2 ist der Server ohne Oberfläche nutzbar.

**Projektkontext (****`openspec/config.yaml`****):** Stack und Regeln aus «Architektur und Technologie-Stack», Sprache Englisch, nur lesende SonarQube-Aufrufe, Datenlast-Regeln aus «Performance und Datenlast».

| Capability | Inhalt | Change |
|---|---|---|
| `mcp-adapter` | stdio-Adapter, Handshake, Weiterleitung an den Manager | 1 |
| `sonar-connection` | Instanzen, Token-Ablage, Versionserkennung, Severity-Modell | 1 |
| `project-overview` | `sonar_``overview, sonar_``list_branches, sonar_``findings_by_rule` | 2 |
| `finding-access` | `sonar_``analyze_rule, sonar_get_finding, Codeausschnitte, Regeltexte, Grössenbudget` | 2 |
| `caching` | Regel-Cache, Projekt- und Matrix-Cache, Parallelität, Wiederholversuche | 2 |
| `tray-manager` | Tray, sechs Seiten inkl. Tools & Permissions, Freigabe-Fenster, Stop/Resume/Restart, Autostart, Client-Einbindung | 4 |
| `windows-packaging` | Velopack, ZIP, Updates, Signieren | 5 |

1. **add-core-and-adapter:** Solution, Core, stdio-Adapter, Pipe, Instanzen und Tokens per Konfigurationsdatei.
2. **add-sonar-tools:** alle lesenden Tools, Versionserkennung, Caches; Manager noch ohne Oberfläche.
3. **add-****docs-and-integration-test****s:** README, Handbuch-Gerüst, Integrationstest gegen SonarQube im Container.
4. **add-tray-manager:** Tray und WPF-Fenster nach dem Design-Proposal.
5. **add-windows-packaging:** Velopack, ZIP, Signieren, Release-Workflow, erster Release.

Changes 1 bis 5 bilden **Phase 1** und enthalten nur lesende Tools; das Freigabemodell (Allowed, Ask, Blocked) ist trotzdem schon voll drin, weil es auch für lesende Tools gilt. Mit dem ersten Release ist Phase 1 abgeschlossen.

**Phase 2** ist ein eigener Change **add-write-tools:** `sonar_comment` und `sonar_set_status` einzeln und im Bulk, Vorschau, Gruppen Comments und Status (ab Werk Blocked), Write-Prüfung im Verbindungstest, Undo im Protokoll, Integrationstest mit Schreiben.

**Abnahme, auf einem Standard-Benutzerkonto ohne Admin-Rechte:**

- Installation, Update und Deinstallation ohne UAC-Abfrage
- Claude Code (Windows) und OpenCode (WSL2) rufen alle Tools erfolgreich auf
- Matrix stimmt für 5 Referenzprojekte mit der SonarQube-Oberfläche überein
- Zielwerte aus «Performance und Datenlast» erreicht
- Kein Token in Log, Antwort oder Konfiguration im Klartext
- Ein Prozess eines anderen Windows-Benutzers kann die Pipe nicht öffnen
- `openspec validate --all` ohne Fehler, alle Changes archiviert

## Phase 3: Strukturinformationen

Phase 3 macht die Struktur aus SonarQube für die KI nutzbar: Sie sieht, welche Projekte zu welchem Portfolio, welcher Application oder welchem Tag gehören, und bekommt Matrix und Findings direkt pro Gruppe. Neu ist ein Tool, drei bestehende Tools bekommen einen Gruppen-Parameter.

| Element | Edition | Inhalt | SonarQube-Aufruf |
|---|---|---|---|
| Projekt-Tag | alle | freie Schlagworte an Projekten | api/components/search_projects mit Facette tags |
| Application | ab Developer | mehrere Projekte als ein Produkt, mit eigenem Branch | api/applications/show |
| Portfolio | ab Enterprise | Projekte, Applications und Unter-Portfolios; Auswahl manuell, per Tag, per Namensmuster oder «alle übrigen» | api/views/list, api/views/show |

**Neues Tool sonar_structure** (Gruppe Overview): liefert den Baum Portfolio → Unter-Portfolio → Application → Projekt, dazu alle Tags mit Anzahl Projekten. Kompakt nur mit Keys, Namen und Anzahl; optional nur ein Teilbaum (`root`). Was die Edition nicht hat, fehlt, und die Antwort sagt warum (z. B. «Portfolios need Enterprise Edition»).

**Gruppen-Parameter für bestehende Tools:**

- `sonar_overview` mit `groupBy` = portfolio, application oder tag: Matrix pro Gruppe (Summe ihrer Projekte), darunter die Projekte. Mit `group` nur eine Gruppe.
- `sonar_findings_by_rule` und `sonar_analyze_rule` mit `scope` = Portfolio-, Application-Key oder Tag: bei Portfolios nimmt die Issue-Suche den Portfolio-Key direkt (Parameter components, geprüft), bei Applications und Tags löst der Server die Gruppe in Projekte auf; die KI muss keine Projektlisten zusammenbauen.
- Die erlaubten Werte für `groupBy` und `scope` stehen im Tool-Schema, passend zur erkannten Edition; Keys der Portfolios und Applications stehen wie die Kurznamen beim AzDO MCP in den Server-Instructions.

**Regeln:**

- Ein Projekt in mehreren Tags oder Applications zählt in jeder Gruppe; die Gesamtsumme zählt jedes Projekt nur einmal. Die Antwort sagt das dazu.
- Hat ein Portfolio Branches festgelegt, gilt dessen Branch-Auswahl statt des Hauptbranches.
- Gezählt wird nur, was das Token sehen darf; ist ein Projekt einer Gruppe nicht sichtbar, steht in der Antwort «n projects not visible», wenn SonarQube die Zahl liefert.
- Freigaben wirken weiter pro Projekt: nach dem Auflösen der Gruppe gilt für jedes Projekt sein eigener Modus; gesperrte Projekte fallen heraus und werden genannt.
- Struktur wird 15 Minuten gecacht; Edition wird beim Verbindungstest erkannt und auf Instances & Tokens angezeigt.

**Oberfläche:** Die Seite Projects bekommt eine Umschaltung Liste / Portfolios / Applications / Tags mit der Ampel-Matrix pro Gruppe.

**OpenSpec:** eigener Change **add-structure** mit Capability `project-structure`; Integrationstest mit Tags im Community Build, Applications und Portfolios gegen eine Instanz mit passender Edition.

## Entwicklung und Test ohne Firmeninstanz

Entwickelt und getestet wird ohne die Firmeninstanz, wie beim Polarion MCP. Die Firmeninstanz kommt erst beim Abnahmetest ins Spiel.

| Stufe | Wogegen | Läuft wo | Prüft |
|---|---|---|---|
| 1 Unit | Fake im Speicher hinter der Schnittstelle ISonarClient | ci.yml, Linux | Tool-Logik: Matrix, Gruppierung, Seiten, Grössenbudget, Freigaben, Fähigkeitserkennung |
| 2 Vertrag | Antwortbeispiele (JSON) in tests/fixtures/, aus den Beispielantworten der Web-API (api/webservices/response_example) | ci.yml | Der Client liest jedes Beispiel korrekt; neue Beispiele aus dem Abnahmetest kommen anonymisiert dazu |
| 3 Integration | SonarQube Community Build im Container mit einem kleinen Testprojekt, dazu ein eigener Simulator nur für die Enterprise-Endpunkte (Portfolios, Applications, Advanced Security) | integration.yml | Alle MCP-Tools Ende zu Ende über stdio, wie Claude Code sie aufruft |
| 4 Echt | Firmeninstanz | manuell, beim Abnahmetest | Lesender Rauchtest mit Prüfliste; Antworten anonymisiert als neue Beispiele für Stufe 2 |

**Simulator für Enterprise-Funktionen:** ASP.NET Minimal API im selben Repo (tests/SonarSimulator), ohne Docker. Varianten per Konfiguration: Version alt/neu, Edition Community/Developer/Enterprise, Advanced Security an/aus, Token nur Browse / mit Administer Issues / ohne Zugriff auf ein Projekt, abgelaufener Token. Fehlerfälle auf Abruf: 401, 403, 404, 429 mit Wartezeit, 503, langsame Antworten, abgebrochene Verbindung. In Phase 2 merkt er sich Schreibvorgänge, damit Vorschau, Schutz vor Überschreiben, Obergrenze und Undo geprüft werden.

**Testdaten:** Generator mit festem Startwert: Projekte mit 0, 500 und 15 000 offenen Findings (über der 10 000-Grenze), mehrere Branches und Pull Requests, Portfolios mit Unter-Portfolios, Applications, Tags.

## Übergabe an Claude Code und Repo-Einrichtung

Das Repo [trosinde/SonarQube-mcp](https://github.com/trosinde/SonarQube-mcp) richtet Claude Code automatisch ein, äquivalent zu trosinde/AzDO-mcp und mit denselben Werten wie beim Polarion MCP. Dieses Konzept liegt dort als docs/konzept/sonarqube-mcp-konzept.md, der UI-Entwurf unter docs/konzept/ui-proposal/.

**Dein Teil:** Claude Code unter Windows im Repo starten und dieses Dokument, den UI-Entwurf und trosinde/AzDO-mcp als Vorlage übergeben. Sonst nichts.

**Change 0 setup-repository:** Skript build/Setup-Repository.ps1 (PowerShell 7, gh mit deinem Login), läuft einmal und ist wiederholbar; am Ende liest es jede Einstellung per gh api zurück und meldet Abweichungen.

| Bereich | Wert (wie AzDO-mcp) |
|---|---|
| Sichtbarkeit | public |
| Merge | nur Squash; Merge-Commit, Rebase und Auto-Merge aus; Branch nach Merge löschen |
| Issues / Wiki / Projects / Discussions | an / aus / aus / aus |
| Sicherheit | Dependabot Security Updates an; Secret Scanning mit Push-Schutz an; Private Vulnerability Reporting an |
| Regelsatz «main protection» | Löschen und Force-Push verboten; Pull Request Pflicht mit 1 Freigabe, veraltete Freigaben verworfen, letzter Push von jemand anderem freigegeben, alle Review-Kommentare aufgelöst, nur Squash; Statuschecks «Build and test (Windows)» und «OpenSpec validate» Pflicht; Admin darf nur über Pull Request umgehen |
| Workflows | ci.yml (Jobnamen exakt wie die Statuschecks), integration.yml, release.yml, signing-test.yml, screenshots.yml; in jedem Workflow permissions: contents: read, nur der Release-Job contents: write; Actions auf Major-Tags wie AzDO, Dependabot wöchentlich gruppiert |
| Releases | Tag v*.*.* oder manuell mit bestehendem Tag; reguläre Releases ohne Zertifikat schlagen fehl, Vorabversionen (-rc) dürfen unsigniert sein |
| Dateien | global.json, Directory.Build.props, Directory.Packages.props, dotnet-tools.json, CLAUDE.md, CONTRIBUTING.md, SECURITY.md, PR-Vorlage, .github/dependabot.yml, .claude/skills und .claude/commands/opsx für OpenSpec, build/Build-Release.ps1, build/Test-ReleaseSignatures.ps1 |

**Neues Signier-Zertifikat:** Das Skript legt ein eigenes selbstsigniertes Zertifikat an, unabhängig von AzDO und Polarion: CN=SonarQube MCP Manager im Speicher Cert:\CurrentUser\My, RSA 3072, 3 Jahre. Export als PFX mit zufälligem Passwort nur im Speicher, gh secret set SIGNING_PFX_BASE64 und SIGNING_PFX_PASSWORD (nie auf der Kommandozeile, im Log oder im Repo), öffentlicher Teil als build/signing/SonarMcp.cer ins Repo, Fingerabdruck in SECURITY.md und Handbuch, temporäre PFX löschen.

**Danach:** Changes 1 bis 5 (Phase 1), Phase 2 und 3 als eigene Changes.

## Offene Punkte und spätere Ausbaustufen

| Punkt | Folge | Vorschlag |
|---|---|---|
| Genaue SonarQube-Version der Firmeninstanz (relativ aktuell) | Konzept geht von 10.8 oder neuer aus (fünf Severities, Übergang Accept); ältere Modelle werden lesend trotzdem unterstützt | In SonarQube unten auf der Seite oder unter `api/server/version` nachsehen, vor Change 1 |
| Edition der Firmeninstanz: Enterprise (Portfolios vorhanden); ob Advanced Security lizenziert ist, erkennt der Server selbst | Bestimmt, ob Portfolios und Dependency Risks verfügbar sind | Mit der Version klären |
| Verhalten der Web-API (Grenzen, Parameter, Rechte) | Am Quellcode geprüft; offen nur die Pull-Request-Liste und die Advanced-Security-Schnittstelle | Integrationstest gegen die Firmeninstanz in Change 2 |
| Grenzwerte (Seitengrössen, Cache-Dauer, Timeouts) | Vorschlagswerte | In `config.json` einstellbar |
| Produktgrenze | Drittes Tray-Icon neben AzDO und Intranet | Entscheiden: getrennt lassen oder später ein gemeinsamer Manager |
| AppLocker/WDAC sperrt `%LOCALAPPDATA%` | Server startet nicht | Wie bei Intranet Scraper früh mit der IT klären |

**Spätere Ausbaustufen:**

- Automatische Freigabe für ausgewählte Regeln, wenn sich das Bulk-Schreiben bewährt hat.
- Dependency Risks als eigene Matrix (nur mit Advanced Security).
- Security Hotspots.
- Phase 3: Strukturinformationen, siehe eigener Abschnitt.
- Pull-Request- und Branch-Vergleich.
- Trend: Matrix über mehrere Analysen.

**Quellen:** [SonarQube MCP Server – Dokumentation](https://docs.sonarsource.com/sonarqube-mcp-server/about-the-mcp-server) · [Community: types/severities ab 10.4 veraltet](https://community.sonarsource.com/t/api-issue-api-issues-search-types-is-deprecated/110588) · [Community: Facette impactSeverities](https://community.sonarsource.com/t/sonar-cloud-api-not-given-the-correct-values/105854) · [SonarQube Group: Zählungen über Facetten](https://groups.google.com/g/sonarqube/c/H6nzjZRqDWM) · Vorlage: Intranet Scraper MCP v2 – OpenSpec für die Neuimplementierung

Bulk-Grenze von 500 Findings pro Aufruf: [Community: Issue count limitation with bulk_change](https://community.sonarsource.com/t/issue-count-limitation-with-bulk-change/36235)

Geprüft am Quellcode der SonarQube-Web-API (GitHub SonarSource/sonarqube, Stand 7.12.2026): [issues/search](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-webserver-webapi/src/main/java/org/sonar/server/issue/ws/SearchAction.java) (branch ab 6.6, pullRequest ab 7.1, impact-Filter ab 10.2, Blocker/Info ab 10.8, components akzeptiert Portfolios, Facette rules) · [bulk_change](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-webserver-webapi/src/main/java/org/sonar/server/issue/ws/BulkChangeAction.java) (bis 500, accept ab 10.4) · [do_transition](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-webserver-webapi/src/main/java/org/sonar/server/issue/ws/DoTransitionAction.java) (Rechte) · [add_comment](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-webserver-webapi/src/main/java/org/sonar/server/issue/ws/AddCommentAction.java) · [project_branches/list](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-webserver-webapi/src/main/java/org/sonar/server/branch/ws/ListAction.java) · [sources/lines](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-webserver-webapi/src/main/java/org/sonar/server/source/ws/LinesAction.java) · [components/search_projects](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-webserver-webapi/src/main/java/org/sonar/server/component/ws/SearchProjectsAction.java) · [10 000-Grenze](https://github.com/SonarSource/sonarqube/blob/master/server/sonar-server-common/src/main/java/org/sonar/server/es/SearchOptions.java). Portfolio- und Application-Endpunkte sowie Advanced Security sind nicht öffentlich im Quellcode und werden im Integrationstest gegen die Firmeninstanz bestätigt.
