# Deck codes waiting on cards

Nine of the QR images added in December 2026 decode cleanly but cannot ship in
`data/decks/` yet: the engine only plays released cards, and each of these decks
uses at least one card that is still in `data/cards/review-needed/`. Most are
C2 cards; the others are the cards written for these decks (Pichu A4-066,
Team Rocket's Rattata B4A-058, Team Rocket's Raticate ex B4A-059, Magearna
A3-123, Eiscue B1-080, Torkoal A3B-010, Tynamo A4a-026, Keldeo B1-070,
Gimmighoul A2b-036, Gholdengo B4A-051, Exeggcute A1a-001, Dratini B4-116,
Dragonair B4-117, Drampa B4-124 and Indeedee ex B1-121, played in
`src/PocketEngine.Tests/QrDeckCardPlayTests.cs`). When a deck's cards are
released, import it with `import-deck.mjs` (add `--energy` where the code
selects none) and move its section out of this file.

## Alolan Raichu

Image: `data/images/deck-codes/alolan-raichu.jpg`. Energy in the code: none selected (pass `--energy`).

Payload: `C5iWnpiWnpidppiaXpiXwJiY7JiY7JiWqJiWqJidTJicmAkAWzYAWzYAW0AAW0AAJAQAJAQAGUYAGUYAR6QA`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| Canari | C2-085 | 1 | in review-needed |
| Copycat | B1-225 | 1 | released |
| Cyrus | A2-150 | 1 | released |
| Electrical Cord | A3a-065 | 2 | released |
| Professor's Research | P-A-007 | 2 | released |
| Serena's Choice | C1-127 | 1 | released |
| Skyla | B4-152 | 1 | released |
| Pikachu | C2-029 | 2 | in review-needed |
| Alolan Raichu | C2-030 | 2 | in review-needed |
| Pichu | A4-066 | 2 | in review-needed |
| Oricorio | A3-066 | 2 | released |
| Miraidon ex | B3a-019 | 1 | released |

## Galarian Perrserker ex

Image: `data/images/deck-codes/galarian-perrserker-ex.jpg`. Energy in the code: none selected (pass `--energy`).

Payload: `C5iWnpiWnpiWlJiaXpiXwJiX6JiWqJiWqJidTJiYQpiYQgkAVLoAVLoAXLwAXLwAG4AAXMYAXMYAVMQAVMQA`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| X-Speed | P-A-002 | 1 | released |
| Copycat | B1-225 | 1 | released |
| Cyrus | A2-150 | 1 | released |
| Dawn | A2-154 | 1 | released |
| Professor's Research | P-A-007 | 2 | released |
| Serena's Choice | C1-127 | 1 | released |
| Team Rocket Grunt | A2b-072 | 2 | released |
| Team Rocket's Rattata | B4a-058 | 2 | in review-needed |
| Galarian Meowth | C2-069 | 2 | in review-needed |
| Magearna | A3-123 | 1 | in review-needed |
| Galarian Perrserker ex | C2-070 | 2 | in review-needed |
| Team Rocket's Raticate ex | B4a-059 | 2 | in review-needed |

## Grimsley

Image: `data/images/deck-codes/grimsley.jpg`. Energy in the code: Darkness.

Payload: `CpiWnpiWnpiY4piXwJidsJidsJiWqJiWqJidTJidTAoAXHYAXHYAXIAAXIAAXIoAXIoAXJQAXJQAFZoAVIgBBw==`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| Repel | A3a-064 | 1 | released |
| Cyrus | A2-150 | 1 | released |
| Grimsley | C2-086 | 2 | in review-needed |
| Professor's Research | P-A-007 | 2 | released |
| Serena's Choice | C1-127 | 2 | released |
| Purrloin | C2-062 | 2 | in review-needed |
| Liepard | C2-063 | 2 | in review-needed |
| Pawniard | C2-064 | 2 | in review-needed |
| Bisharp | C2-065 | 2 | in review-needed |
| Gimmighoul | A2b-036 | 1 | in review-needed |
| Gholdengo | B4a-051 | 1 | in review-needed |

## Lugia ex

Image: `data/images/deck-codes/lugia-ex.jpg`. Energy in the code: Water.

Payload: `D5iWnpiWnpidkpidkpiaXpiXwJidJJidJJiYkpiXZpiWqJiWqJiYOJidTJicrAUALWQAXSAAXSAAWw4AWw4BAw==`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| Silver Feather | C2-083 | 2 | in review-needed |
| Copycat | B1-225 | 1 | released |
| Cyrus | A2-150 | 1 | released |
| Eviolite | C1-123 | 2 | released |
| Ilima | A3-149 | 1 | released |
| Leaf | A1a-068 | 1 | released |
| Professor's Research | P-A-007 | 2 | released |
| Red | A2b-071 | 1 | released |
| Serena's Choice | C1-127 | 1 | released |
| Soothing Shore | B4-154 | 1 | released |
| Eiscue | B1-080 | 1 | in review-needed |
| Lugia ex | C2-079 | 2 | in review-needed |
| Piplup ex | C2-025 | 2 | in review-needed |

## Mega Delphox ex

Image: `data/images/deck-codes/mega-delphox-ex.jpg`. Energy in the code: Fire.

Payload: `DJiaDpiaDpiWnpiWnpiYYJiYYJiWlJiXwJiWqJiWqJidTJidTAgAH3wAWhQAWhQAWpYAVgQAVgQAWqAAWqABAg==`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Flame Patch | B1-217 | 2 | released |
| Poké Ball | P-A-005 | 2 | released |
| Rare Candy | A3-144 | 2 | released |
| X-Speed | P-A-002 | 1 | released |
| Cyrus | A2-150 | 1 | released |
| Professor's Research | P-A-007 | 2 | released |
| Serena's Choice | C1-127 | 2 | released |
| Torkoal | A3b-010 | 1 | in review-needed |
| Fennekin | C2-012 | 2 | in review-needed |
| Braixen | C2-013 | 1 | in review-needed |
| Fuecoco ex | C1-025 | 2 | released |
| Mega Delphox ex | C2-014 | 2 | in review-needed |

## Mega Eelektross ex

Image: `data/images/deck-codes/mega-eelektross-ex.jpg`. Energy in the code: none selected (pass `--energy`).

Payload: `CpiWnpiWnpiYYJiYYJidppiXwJiWqJiWqJidTJidTAoAKNIAKNIAW3IAGUYAVuoAVuoAVv4AVv4AW3wAW3wA`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| Rare Candy | A3-144 | 2 | released |
| Canari | C2-085 | 1 | in review-needed |
| Cyrus | A2-150 | 1 | released |
| Professor's Research | P-A-007 | 2 | released |
| Serena's Choice | C1-127 | 2 | released |
| Tynamo | A4a-026 | 2 | in review-needed |
| Eelektrik | C2-035 | 1 | in review-needed |
| Oricorio | A3-066 | 1 | released |
| Pawmi | C1-048 | 2 | released |
| Pawmot | C1-050 | 2 | released |
| Mega Eelektross ex | C2-036 | 2 | in review-needed |

## Mega Starmie ex

Image: `data/images/deck-codes/mega-starmie-ex.jpg`. Energy in the code: none selected (pass `--energy`).

Payload: `DZiWnpiWnpiWlJiaXpiXopiXopiWqJiWqJiXKpiXKpidTJicrJicrAcAWtwAWtwALQAAWuYAWuYAWw4AWw4A`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| X-Speed | P-A-002 | 1 | released |
| Copycat | B1-225 | 1 | released |
| Giant Cape | A2-147 | 2 | released |
| Professor's Research | P-A-007 | 2 | released |
| Sabrina | A1-225 | 2 | released |
| Serena's Choice | C1-127 | 1 | released |
| Soothing Shore | B4-154 | 2 | released |
| Staryu | C2-020 | 2 | in review-needed |
| Keldeo | B1-070 | 1 | in review-needed |
| Mega Starmie ex | C2-021 | 2 | in review-needed |
| Piplup ex | C2-025 | 2 | in review-needed |

## Alolan Exeggutor ex

Image: `data/images/deck-codes/alolan-exeggutor-ex.jpg`. Energy in the code: none selected (pass `--energy`).

Payload: `C5iWnpiWnpiafJiafJiXwJiW7piW7pibvJiWqJiWqJidTAkACGYACGYAQTIAVZYAVZYAVaAAVaAAVTwAVTwA`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| Quick-Grow Extract | B1a-067 | 2 | released |
| Cyrus | A2-150 | 1 | released |
| Erika | A1-219 | 2 | released |
| Fragrant Forest | B3-153 | 1 | released |
| Professor's Research | P-A-007 | 2 | released |
| Serena's Choice | C1-127 | 1 | released |
| Exeggcute | A1a-001 | 2 | in review-needed |
| Celebi | B3-004 | 1 | released |
| Cutiefly | C1-014 | 2 | released |
| Ribombee | C1-015 | 2 | released |
| Alolan Exeggutor ex | C1-005 | 2 | released |

## Giratina ex

Image: `data/images/deck-codes/giratina-ex.jpg`. Energy in the code: none selected (pass `--energy`).

Payload: `C5iWnpiWnpiaXpiaXpiXwJidJJidJJiWqJiWqJictpictgkAUSIAUSIAUSwAUSwAUXIAWPwAWPwALv4ALv4A`

| Card | Print | Count | Status |
| --- | --- | --- | --- |
| Poké Ball | P-A-005 | 2 | released |
| Copycat | B1-225 | 2 | released |
| Cyrus | A2-150 | 1 | released |
| Eviolite | C1-123 | 2 | released |
| Professor's Research | P-A-007 | 2 | released |
| Rainbow Cave | B4-155 | 2 | released |
| Dratini | B4-116 | 2 | in review-needed |
| Dragonair | B4-117 | 2 | in review-needed |
| Drampa | B4-124 | 1 | in review-needed |
| Giratina ex | C1-101 | 2 | released |
| Indeedee ex | B1-121 | 2 | in review-needed |
