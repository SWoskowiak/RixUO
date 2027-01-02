# Trees cut into parts

Most trees of the game are two pictures, a trunk and the leaves over it. Some are one, and would sway as one piece. For those
there is a map here, named after the graphic (`0C9E.png`), that says which part each pixel of its art belongs to. There is no
art in it: the client cuts the art of the player's own game by it, at the login screen.

| Part | Trunk | Its leaves |
| --- | --- | --- |
| 1 | `#C82828` red | `#78E678` light green |
| 2 | `#2850DC` blue | `#147828` dark green |
| 3 | `#E6BE1E` yellow | `#8CF0E6` turquoise |

The trunks sway together, each a little farther or less far than the others, and leaves with the trunk of their number. Change a map with any pixel editor, without smoothing.

It must be as large as the art, and have a colour exactly where that has a pixel. Else (a shard with another picture there) it is
not used, and the tree is taken apart by height alone (`Game/Plants/TreeSway.cs`).
