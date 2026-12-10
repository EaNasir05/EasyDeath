# Class Diagram Generator

> Draw a UML class diagram of your Unity C# scripts inside the Editor, export it, and turn a PlantUML diagram back into C# scripts.

Version 3.0.0 · Unity 6000.0 LTS or later · Editor only

Full documentation: https://julestools.gitbook.io/julestools-docs/documentation/tools/class-diagram-generator

---

## What it does

* **Diagram tab**: tick the scripts to include. The window reads their compiled types and draws the diagram in a live preview: classes, interfaces, structs, enums and records, their fields, properties, events and methods, and the links between them (inheritance, interfaces, associations, dependencies), associations and dependencies labelled with the member names that create them. Drag to pan, use the mouse wheel to zoom, double-click a box to open its script.
* **Export** the diagram to a PlantUML file (`.puml`), a Mermaid file (`.md` or `.mmd`), an SVG picture, or a plantuml.com web link. Opening the web link sends the diagram to plantuml.com; the other formats stay on your machine.
* **Skeleton tab**: pick a `.puml` file inside `Assets` and a folder, and get one C# script per type, with its namespace, fields, properties, events and method stubs. Files that already exist are skipped by default, and a type that already exists elsewhere in the project, generic types included, is not generated a second time.

The tool is Editor only: its code is in an Editor-only assembly (`JulesTools.ClassDiagramGenerator.Editor`) and it ships no file in a `Resources` folder, so nothing ends up in your builds.

**Updating from 2.x?** Importing a package does not delete old files. Delete `Assets/ClassDiagramGenerator/Resources`: these 2.x images (about 11 MB) go into your builds. Delete `ClassDiagramGenerator_Documentation.pdf` and `README.txt` from the same folder too, if they are there. The menu moved to **Tools > JulesTools > Class Diagram Generator**.

---

## Installation

1. Import the package from the Asset Store (Window > Package Manager > My Assets).
2. Open the window: **Tools > JulesTools > Class Diagram Generator**.

The package also installs `Assets/JulesTools/Core`, the UI kit shared by all JulesTools tools. Keep it while any JulesTools tool is installed.

---

## Usage

**Code to diagram**

1. On first open, the window lists the scripts of `Assets/Scripts`, `Assets/_Project` or `Assets`. To list others, assign a folder or a `.cs` file to **Folder or .cs** and click **Scan**, or drop them on the drop zone. Third-party folders (Plugins, TextMesh Pro, Samples...) start unticked.
2. Tick the scripts to include. The preview redraws by itself.
3. Pick a **Format** (**PlantUML**, **Mermaid**, **SVG** or **Web link**), check the **File** path, and click **Export diagram**.

**Diagram to code**

1. Open the **Skeleton** tab and assign a `.puml` file to **Diagram**.
2. Set **Scripts to**, and keep **Skip files that already exist (recommended)** ticked. Unticked, **Generate scripts** asks before it replaces the scripts already in the folder.
3. Click **Generate scripts**. Skipped files and warnings are listed in the Console.

---

## Good to know

* The diagram comes from the last successful compilation. A script that is not compiled yet is read from its text, less precisely, and the status line warns you.
* Generated scripts get the `using` lines for the types they use from `System`, `System.Collections`, `System.Collections.Generic`, `UnityEngine` and the other namespaces of the diagram. Add any other `using` line by hand (`TMPro`, `UnityEngine.UI`...).
* A class that derives from an abstract class of the diagram gets `override` on the methods that implement its abstract methods. If it is not abstract itself, it also gets a stub that throws for each abstract method it does not declare.
* The search above the script list filters it. **All**, **None** and **Invert** only change the scripts it shows.
* Exporting to the path of an existing file replaces it.
* Outputs go to `Assets/ClassDiagramGeneratorOutput` by default.
* The window keeps its settings while it stays open, including when scripts recompile. Closing it brings the defaults back.
