from dataclasses import dataclass


@dataclass(frozen=True)
class Reference:
    document: str
    pointer: tuple[str | int, ...]
    target_kind: str
    target_key: str | int
