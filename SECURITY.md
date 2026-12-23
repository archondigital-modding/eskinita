# Security

## Supported versions

| Version | Security fixes |
|---|---|
| 0.6.x (beta) | Yes |
| Older | No, please update |

## Report a problem

Please do not open a public issue for a security problem. Use **Security > Report a vulnerability** on this repository's GitHub page. Only the maintainer can read it.

Tell us the version of the mod, what happens, how to repeat it, and what somebody could do with it. This is a hobby project of one person: expect a first answer within about a week.

For anything else, such as crashes and houses that look wrong, open a normal issue with your `Eskinita.log`.

## What this mod can and cannot do

A code mod for Cities: Skylines II runs with the same rights as the game. There is no sandbox, so only install mods that you trust, and get this one only from this repository or from its page on Paradox Mods.

Eskinita itself:

- does not go online, and collects or sends no data;
- does not read or write files of its own. The game writes its log, and your city's save holds what you build;
- does not start other programs, and uses no native code;
- contains no passwords, keys or accounts.

Two things may look unusual in a scan:

- `Eskinita.dll` contains a second library, `Eskinita.Main.dll`, and loads it from memory once Placemaker is running. Its source is in `Mod/`, and nothing is downloaded.
- It uses Harmony, which comes with Placemaker, to change three of Placemaker's own functions while the game runs. All of them are in `Mod/Game/PlacemakerLink.cs`.

## Review

The source code was last reviewed for security on 23 December 2026 (version 0.6.1), as a part of the author's development workflow. That covered use of the network, files, processes and native code, loading of libraries, changes to other mods, reading of data, secrets in the repository, and known vulnerabilities in the test packages. No open problems were found.

The review was done with AI tools. It is not an audit by an independent company, and it does not cover the game, Placemaker or other mods.
