# Echo local Ansight diagnostics

Echo uses the native macOS Ansight SDK in explicitly enabled local builds:

```sh
ECHO_ANSIGHT=1 scripts/desktop
```

Ordinary builds do not link or initialize Ansight. The local build automatically
connects to the resident Ansight host on this Mac. No enrollment token or camera
permission is needed. Start the host with `ansight host run` if it is not running.

Discover the live session and tools:

```sh
ansight session list --connected --app-id dev.matthewr.echo --json
ansight app tools SESSION_ID --category echo --detail full --json
ansight app call SESSION_ID echo.viewer_state --arguments '{}' --json
```

The tools use the active viewer, or an explicit `window` from `echo.viewer_state`.
Arguments are strings. Camera positions use the model's world coordinates.

| Tool | Policy | Purpose |
| --- | --- | --- |
| `echo.viewer_state` | Read | Loaded model paths, counts, cameras, project and run artifacts |
| `echo.camera_get` | Read | Camera position, target and projection |
| `echo.camera_set` | Write | `action`: fit, north, east, top, or lookAt with `position` and `target` JSON arrays |
| `echo.display_set` | Write | `showBackFaces`: true or false; also updates the remembered UI preference |
| `echo.surface_pick` | Read | `x`, `y`: normalized viewport coordinates from its top-left; returns triangle, world position, normal and UV |
| `echo.mesh_boundaries` | Read | Weld UV seams and inspect open edges; `limit`: 1–100 largest components |
| `echo.viewport_capture` | Read | Save the current SceneKit viewport as a temporary PNG and return its path and camera |

Boundary components include the scan's exterior perimeter. They are not all
repairable holes. Inspection covers the currently visible mesh/LOD, with a limit
of three million triangles. Picking uses displayed geometry indices, which may
differ from saved pipeline face indices. Captures are written outside the repository.

Only these exact tools receive runtime grants. Reflection, file-system tools,
secure storage and arbitrary commands are not registered. Echo submits screenshots through the SDK every two seconds while an Echo window
is visible and connected. SceneKit viewers use the actual rendered viewport;
other windows use AppKit content capture. Images appear in the Ansight session
and are limited to 1600 pixels wide. Network and touch recording are disabled.
The separate capture tool also provides an on-demand local PNG.

Build and test the enabled configuration with:

```sh
ECHO_ANSIGHT=1 swift build --package-path source/macos -c release
ECHO_ANSIGHT=1 swift test --package-path source/macos -c release
```

To produce an explicitly local diagnostic app bundle, set `ECHO_ANSIGHT=1` when
running `scripts/package-mac.sh`. Leave it unset for distributable builds.
