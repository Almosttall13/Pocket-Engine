# Font resources

The client bundles only fonts under the SIL Open Font License 1.1, which allows bundling and redistribution with software. The license texts are `OFL-Inter.txt` and `OFL-Jost.txt`; sources, versions and SHA-256 hashes are in `manifest.json`.

| Role | Face | Weight |
| --- | --- | --- |
| Names | Inter ExtraBold | 800 |
| Prose | Inter Regular | 400 |
| Numbers | Jost Black (latin subset) | 900 |

Jost stands in for the geometric Futura look on numbers; Inter stands in for the humanist sans used in the design. Proprietary fonts are not stored in this repository.

When a local font folder holds the design faces (Gill Sans Nova Heavy and Book, Futura Heavy), each role uses its design face instead; see `ClientFonts.cs` for the folders and file names searched. Those files are read from the user's machine at run time and are never copied into the repository or the packages.
