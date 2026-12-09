from dataclasses import dataclass


@dataclass(frozen=True)
class Entity:
    kind: str
    key: str | int
    document: str
    pointer: tuple[str | int, ...]
    key_field: str
