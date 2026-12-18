# Your test builds

Drop builds here to include them in the regression check (`ExileBuilder.Spike --regression`):

- a `.txt` file with one PoB build code or pobb.in / pastebin link per line (for example `links.txt`; blank lines are ignored), or
- a `.xml` build file from your PoB builds folder (usually `Documents\Path of Building\Builds`).

Each build is run through PoB's own headless engine and through ExileBuilder's bridge, and every value must match.
The Phase 0 goal is 20 builds covering different archetypes: attacks, spells, DoT, minions, totems, traps and mines, CI/low life, and so on.
