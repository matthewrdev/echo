# Echo.Metadata

Reads metadata and original payloads from photos. It exposes structured capture properties used by project import and camera hints.

## Main classes

- [MetadataReader.Read](MetadataReader.cs) — read normalized capture fields or complete grouped metadata.
- [MetadataReader.Read(string, string)](MetadataReader.cs) — extract an original tagged binary payload without re-encoding it.
