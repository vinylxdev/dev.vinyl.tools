# Vinyl's Unity Tools

Install using VCC or ALCOM using my [repository](https://www.vinyl.dev/projects#vpm-title) link:
```
https://www.vinyl.dev/vpm/index.json
```

Some tools I made to make my life not painful in Unity. Usually my own implementation of other existing things to make them work how I need them to.

## Features
* Native Face Tracking Emulator
* Skinned Mesh Updater (old)

The Native Face Tracking Emulator runs in Play mode. Its `EyeLook` inputs move each eye using the eye bones and rotation states configured in the avatar descriptor's **Eye Look** settings. **Eye Gaze Mode** selects bone rotation, face tracking blendshapes, or both. Reset Inputs returns the gaze to neutral; stopping emulation restores the original eye rotations.
