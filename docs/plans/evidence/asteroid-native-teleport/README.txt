The original reproducer.zip preserves the initial Static-to-Kinematic diagnostic. Its untreated failures and treated results remain attributed in report.json.
The final reproducer-rigid.zip contains the production-equivalent Rigid-to-Kinematic transform-history reset, which preserves existing native area contacts.

Extract either archive into an empty directory; run: dotnet build TeleportProbe.csproj
Run installed Godot 4.7.2 console with:
  --headless --path <directory> -- --target=origin --mode=active --bodies=6000 --pieces=16
This untreated case stalls. The diagnostic watchdog aborts after 45 seconds without a process callback; CLR shutdown assertions are timeout artifacts.
Add --reset-mode to enable the native transform-history reset and verify destination collision.
Use --target=far for an equally distant non-origin jump; --distance=600000 for the smaller-coordinate control.
Bare control omits --bodies; inactive control uses --mode=inactive. Reset is opt-in.

Final Rigid control: --target=origin --mode=active --bodies=6000 --pieces=16 --distance=600000 --reset-mode
Result: 180 samples, maximum wall frame 16.8151 ms, destination collision restored.
The 22 focused real-engine tests also verify celestial membership, ordinary movement, client discontinuities, dead-ship reuse, native transform/velocity, and destination collision.
These synthetic measurements isolate the engine behavior; final ten-player transport and rendered samples are reported separately.
