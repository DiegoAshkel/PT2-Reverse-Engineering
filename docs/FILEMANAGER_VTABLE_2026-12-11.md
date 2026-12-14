# Core.dll — FFileManager base vtable and dispatch contract

**Checkpoint:** 2026-12-11  
**Binary:** `Core.dll`, ImageBase `0x10100000`.

## 1. Base constructor and vtable

The two exported constructor overloads resolve to:

- `FFileManager()` at VA `0x10101C10`.
- `FFileManager(const FFileManager&)` at VA `0x10101C20`.

Both constructor bodies assign the same vtable pointer:

```asm
10101C10:
    mov eax, ecx
    mov dword ptr [eax], 0x10170260
    ret

10101C20:
    mov eax, ecx
    mov dword ptr [eax], 0x10170260
    ret 4
```

Therefore the base-class vtable begins at VA `0x10170260`.

## 2. Relevant vtable entries

The first entries are:

| Slot | VA of slot | Function pointer | Meaning from symbol/disassembly |
|---:|---:|---:|---|
| 0 | `0x10170260` | `0x10101BA0` | Base destructor/helper slot. |
| 1 | `0x10170264` | `0x10162166` | Pure virtual handler. |
| 2 | `0x10170268` | `0x10162166` | Pure virtual handler. |
| 3 | `0x1017026C` | `0x10101BB0` | `CreatePristonFileReader` dispatch wrapper. |
| 4 | `0x10170270` | `0x10101BC0` | `CreatePristonFileWriter` dispatch wrapper. |
| 5–16 | `0x10170274`–`0x101702A0` | `0x10162166` | Pure virtual entries. |
| 17 | `0x101702A4` | `0x101016C0` | Base implementation. |
| 18 | `0x101702A8` | `0x10162166` | Pure virtual entry. |
| 19–22 | `0x101702AC`–`0x101702B8` | `0x10101BD0`–`0x10101C00` | Base implementations. |

The two reader/writer wrappers are:

```asm
10101BB0:
    mov eax, [ecx]
    jmp dword ptr [eax+0x04]

10101BC0:
    mov eax, [ecx]
    jmp dword ptr [eax+0x08]
```

This is the key dispatch detail: a call to the public `FFileManager::CreatePristonFileReader` wrapper ultimately dispatches to **vtable slot 1** (`this->vtable[1]`); writer dispatches to **slot 2** (`this->vtable[2]`). Those two slots are pure virtual in the base vtable.

## 3. Consequence for the concrete implementation

The concrete manager must provide implementations for at least the reader and writer slots at offsets `+0x04` and `+0x08`. The Core base class supplies the public dispatch wrappers but not the actual reader/writer bodies.

This aligns with the `FArchive` investigation: the concrete `FFileManager` creates/returns an `FArchive`, and the concrete archive's virtual `Serialize` performs the actual read.

## 4. Where the concrete class has not been found

A static byte scan of the supplied on-disk modules found no direct references to the base vtable address `0x10170260` or constructor addresses `0x10101C10`/`0x10101C20` in:

- `Engine.dll`
- `Window.dll`
- `Playgame.DLL`
- `Editor.dll`
- `Playdata.dll`
- packed on-disk `PT2.exe`

`Engine.dll`, `Window.dll`, and `Editor.dll` do import/use `GFileManager` and the public file APIs. `Engine.dll` imports `CreatePristonFileReader`/`Writer`; it does not statically import the base constructors in the examined import table.

This does **not** rule out dynamic symbol resolution, custom vtable initialization, or code hidden in the packed `PT2.exe`. It does mean the static evidence currently does not support assigning the concrete global manager to `Engine.dll`.

## 5. Current best location hypothesis

The remaining likely locations are:

1. The reconstructed code in `PT2.exe`'s virtual-only `PRISTONI` section.
2. A dynamically loaded module not visible in the on-disk imports.
3. A protection/launcher component that prepares code or modules before the engine initializes.

The newly identified launcher flow starts `Bin\\PT2.exe` using `ShellExecuteA` and supplies `-CONNECT`, `-LE`, and `-SEED=<GUID>`. The next required evidence is a runtime memory snapshot of `PT2.exe` after its bootstrap has populated `PRISTONI`, then a search of that snapshot for the Core constructor/vtable setup and the call to `appInit`.
