PB02 shared convex geometry / Surface Interaction Lab candidate
Extract over the solution root after PB02D_Consolidated_Integration_Candidate.
Run: py Tools\pb02_surface_validate.py
Launch TEST / SURFACE INTERACTION LAB from level select.
See Docs\Architecture\PB02_Surface_Integration_Candidate.md for manual steps and limitations.
New surfaces/platforms are RIGID BODY ONLY; the character ground query is a diagnostic probe, not live locomotion. The legacy character motor and experimental unified mode are retained. C# tests/build were not executed in the preparation environment; 25 Python preflight checks passed. No GPU-specific feature required.
