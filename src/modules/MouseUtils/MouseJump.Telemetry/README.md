# MouseJump.Telemetry

This is a small, stand-alone, local-only diagnostic telemetry library used by Mouse Jump for measuring performance timings during development.

It is **not** PowerToys product telemetry, and it doesn't replace or bypass it. It doesn't send any data to Microsoft or to any other external service.

- It's disabled by default. Until it's explicitly started, calls to it are no-ops with negligible overhead.
- When it's enabled, it only writes timing and event records to a local file in the Mouse Jump log folder.

It's aimed at performance tuning during development, for example measuring how long screen capture, blurring and preview rendering take.
It is not intended to collect data from end users.
