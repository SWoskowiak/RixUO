# Sounds

Ambient sounds the client plays itself, apart from the UO sound files.

## Rain ambience

`rain-ambience.mp3` plays while it rains, from the server's weather or the Video options' weather preview. It is louder for heavier rain. Indoors it is low-passed and quieter. "Indoors" means anything overhead, the same check that hides upper floors and roofs. Going in or out blends between the two sounds in about a third of a second. The sound fades in when rain starts and fades out when it stops. It follows the Sound volume and mute, and can be turned off with **Options > Sound > Rain ambience**. **Weather volume**, just below that checkbox, sets the level of all weather sounds (the rain and the client's thunder and wind) on top of the Sound volume.

The recording is 2 minutes 3 seconds of steady rain on trees (44.1 kHz, 256 kbps joint stereo, 3.9 MB). It was cut on whole MP3 frames from 3:06 of "Heavy Raining (rain on tree, natural clear sound)" by adsabbhelp (file `adsabbhelp-heavy-raining-rain-on-tree-natural-clear-sound-abbas-ali-quiet-life-relaxing-music-11938.mp3`). The recording repeats an 18-second stretch about seven times, and that stretch had a digital crackle in the right channel at 2.7 seconds: a burst of 11 samples (a quarter of a millisecond) swinging between full negative and full positive. It was repaired by decoding to WAV, bridging those 11 samples in each repeat with a straight line between the clean samples either side, and re-encoding at the same 256 kbps with LAME (ffmpeg, no tags). Nothing else was changed, and the sharp raindrops at about 8.3 and 11.9 seconds of each repeat are real. The client loops it with a 3-second crossfade, so it has no audible seam and plays for as long as the rain lasts.

`rain-ambience.json` holds the tuning: loudness for light and heavy rain, the indoor volume and muffle, and the fade times. The file explains each setting. The client rereads it about once a second while it rains, so you can tune it by ear in game. During development `scripts/run-dev.ps1` points the client at this folder in the repo, through the particles folder setting (`RIXUO_SOUNDS_DIR` overrides it).

To replace the recording, use a 16-bit stereo MPEG-1 layer III file of steady rain, and keep it short: the loop hides the length.
