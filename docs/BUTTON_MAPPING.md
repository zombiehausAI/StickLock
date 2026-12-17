# Button Mapping & Visual Controller Schematics

StickLock includes a comprehensive controller mapping inspector and visual remapping suite designed to view, edit, and rebind buttons, switches, and axes directly inside your game's configuration files without needing to open the game.

---

## 1. Overview & Features

* **Dual-View Interface**:
  * **List View**: A high-density MFD table displaying all detected controller inputs, action maps, and active bindings with instant search and per-stick filtering.
  * **Visual Schematic View**: Interactive schematics of your physical controllers with a callout pin for every button, switch, hat, dial, and axis (see section 4 for how to read them).
* **Modular Multi-Panel Hardware Detection**:
  * Automatically detects modular side expansion panels from DirectInput product strings (e.g., `VKBsim Gladiator EVO R SEM FSM.GA`).
  * Seamlessly mounts the **GNX-SEM** (Side Extension Module) and **GNX-FSM-GA** (Front Side Module - General Aviation) alongside the primary Space Combat Grip and EVO Base.
  * Supports **Omni Throttle** angled adapter configurations for dual-stick (HOSAS) space flight setups.
* **Direct Game Rebinding**:
  * Click **REBIND** on any action or click any visual pin on the stick schematic.
  * Choose your target controller slot and input switch or enter a direct input code.
  * StickLock writes the rebind directly into `actionmaps.xml` (creating automatic timestamped backups before writing) and mirrors changes to your custom mappings folder.
* **Clear Bindings**:
  * Remove unused or accidental bindings with one click.
* **Live Input Detection**:
  * Moving a stick or pressing a button lights the matching pin. Windows reads DirectInput; Linux reads the kernel joystick interface (`/dev/input/jsN`), which needs no special permissions on most distributions. Buttons are numbered in HID order on both, so `button5` is the same input everywhere.

---

## 2. Supported Controller Hardware Schematics

| Controller Layout | Category | Modules Supported |
| :--- | :--- | :--- |
| **VKB Gladiator EVO Right** | Flight Stick | Space Combat Grip (SCG), EVO Base, GNX-SEM, GNX-FSM-GA, GNX-THQ |
| **VKB Gladiator EVO Omni Throttle Left** | Omni Throttle | Angled SCG Grip, EVO Base, Strafe / Throttle Axes |
| **Generic Flight Stick** | Joystick | Fallback layout for standard DirectInput sticks |

---

## 3. How to Rebind

1. Open StickLock and select the **BUTTON MAPPINGS** tab.
2. Switch between **List View** and **Visual Schematic**.
3. In **Visual Schematic**:
   * Green pins indicate inputs that are actively mapped to a game action.
   * Blue pins indicate unmapped physical controls.
   * Hover over any pin to see the control label and its currently mapped action.
   * Click any pin to open the **Map / Rebind Action** dialog.
4. Select your target controller and new input, then click **SAVE BINDING**.

---

## 4. Reading the Schematic

The picture stays uncluttered by default (just button numbers) and adds detail in layers you can switch on:

* **Pin color = action family.** Star Citizen has about 40 action categories, so StickLock groups them into seven families: **Flight**, **Weapons**, **Targeting & Scanning**, **Power & Defense**, **Cockpit & Systems**, **Mining & Utility**, and **On Foot & Vehicles** (anything else is grey). Unmapped pins are dimmed so mapped ones stand out.
* **Legend chips** above the diagram show which families appear on the current view and how many pins each has. Click a chip to isolate that family (everything else fades); click it again to show all.
* **Buttons / Actions toggle.** *Buttons* shows the number (`B14`). *Actions* shows a short action name instead, dropping filler words and keeping the end of long names, because that is usually what tells them apart (`Preset…Guns0` vs `Preset…Guns2`). Names are cut to fit the callout box, so hover a pin or check the list for the full text.
* **`+N` marker.** The same physical input is often bound in several action maps (for example once in the cockpit/seat map and once in flight). A pin shows the first binding plus `+N` for the others; select it to see all of them.
* **Hide unmapped** removes the unmapped pins entirely for a cleaner view.
* **Hover** a pin for a tooltip listing its bindings, categories, and whether an axis is inverted.
* **Inspector** (below the diagram): select a pin to list every binding on that input. Each has its own **Rebind** and **Clear** buttons, and **Add Another Action** maps an additional action to the same input.
* **Mapped-on-this-view list** (bottom): every bound input on the current module, grouped by family and sorted by button number. Hovering a row lights up its pin; clicking selects it.
