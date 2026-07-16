# Rhythm Arcade UI

The arcade UI uses one independent UXML document per screen. `RhythmArcadeFlow` changes the `PanelRenderer` source asset when navigation moves to another screen.

## Where to edit things

- **Layout and visible text:** `Screens/*.uxml`
- **Visual styling:** the matching `Screens/*.uss`, plus shared rules in `RhythmArcadeStyles.uss`
- **Buttons, labels, panels, and other UXML element animations:** Unity menu **Rhythm Arcade > UI Designer**
- **Persistent character and animations between pages:** Unity menu **Rhythm Arcade > Page Transitions**
- **Song data, difficulty ratings, and playlists:** `RhythmChartLibrary`

Do not put designer-authored text in `RhythmArcadeFlow`. The flow should only replace values that are genuinely runtime data, such as a score, song name, volume percentage, or leaderboard row.

## Character animation ownership

The character does not belong to any individual page UXML. `PersistentCharacterScreen.uxml` is loaded into a separate PanelRenderer above the current page and survives page replacement.

Use **Rhythm Arcade > Persistent Character** to assign a different placement, idle, input reaction, Page Enter, and Page Exit for every page. The Page Transitions window then adds route-specific animation between a particular start and destination page.

In a route, **Character Exit** and **Character Transition** are consecutive route-specific parts before the page swap. **Character Enter** plays after the destination UXML loads. Page presets and full-screen PNG frames may be enabled together.

## Ordinary element animation

Use UI Designer for named elements inside page UXML: buttons, labels, panels, icons, and decorations. When an input occurs, every configured element on the active page that has frames for that event receives it. Page Start and Page End are likewise broadcast to every configured element, rather than only to the selected button.

## Runtime class responsibilities

- `RhythmArcadeFlow`: navigation and coordination between gameplay and UI.
- `UiToolkitSpriteAnimator`: plays one element's idle/input sprite animation. It does not decide which page is active.
- `UiToolkitPageTransitionAnimator`: owns the persistent character and plays route transitions while one page is replaced by another.
- `ArcadeUiAnimationProfile`: designer data for named UXML elements.
- `ArcadeUiPageTransitionProfile`: designer data for page-to-page routes.

The component inspectors intentionally show only required settings initially. Foldouts contain fallback and compatibility settings that normally should not need changing.
