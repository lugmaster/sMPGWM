from dataclasses import dataclass


@dataclass(frozen=True)
class Collection:
    document: str
    pointer: tuple[str | int, ...]
    kind: str
    key_field: str
