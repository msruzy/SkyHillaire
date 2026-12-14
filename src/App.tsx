import { useMemo, useState } from 'react';
import { Copy, Check, FileCode2, FolderTree, Layers, Search, Terminal } from 'lucide-react';

const rawModules = import.meta.glob(
  [
    '/Directory.Build.props',
    '/Directory.Packages.props',
    '/NuGet.config',
    '/PmndrsSky.csproj',
    '/PmndrsSky.sln',
    '/README.md',
    '/Framework/**/*',
    '/Core/**/*',
    '/Stars/**/*',
    '/Sky/**/*',
    '/Water/**/*',
    '/Demos/**/*',
    '/Shaders/**/*',
  ],
  { query: '?raw', import: 'default', eager: true }
) as Record<string, string>;

interface FileEntry {
  path: string;
  group: string;
  name: string;
  content: string;
  lines: number;
}

const PIPELINE_STAGES = [
  { stage: '1. Ephemeris & Grade', detail: 'NOAA SolarPosition, Sidereal Stars, SunTransmittance, 3D LUT Keyframe Grading' },
  { stage: '2. Atmosphere LUTs (GLSL)', detail: 'Transmittance -> MultiScatter -> SkyView -> 3D Aerial Perspective Froxel LUT' },
  { stage: '3. SkyCube & PMREM (GLSL)', detail: '256px SkyCube -> Mip Downsample -> GGX Filtered Importance Sampling + Integrate' },
  { stage: '4. 16 Sky + IFFT Ocean Demos', detail: 'pmndrs/sky (01..25, C1..C6, Fuji, LUTs) + 6-Cascade IFFT CDLOD Ocean (#17)' },
  { stage: '5. Post & ImGui (SDL3)', detail: 'Volumetric Shafts / Bloom -> Haze/Height Fog -> ACES/AgX + Dither -> ImGui' },
];

function classifyGroup(path: string): string {
  const clean = path.replace(/^\//, '');
  if (clean.startsWith('Demos/')) return 'Demos (All 19 Scenes + UI)';
  if (clean.startsWith('Water/')) return 'Water Ocean Engine (html-water-effect)';
  if (clean.startsWith('Sky/')) return 'Sky Engine';
  if (clean.startsWith('Core/')) return 'Core & Ephemeris';
  if (clean.startsWith('Stars/')) return 'Stars & Milky Way';
  if (clean.startsWith('Framework/')) return 'Framework (Vulkan 1.3 + SDL3 + ImGui)';
  if (clean.startsWith('Shaders/')) return 'Shaders (GLSL #version 450)';
  return 'Project Root';
}

export default function App() {
  const files = useMemo<FileEntry[]>(() => {
    return Object.entries(rawModules)
      .map(([rawPath, content]) => {
        const clean = rawPath.replace(/^\//, '');
        return {
          path: clean,
          group: classifyGroup(clean),
          name: clean.split('/').pop() || clean,
          content,
          lines: content.split('\n').length,
        };
      })
      .sort((a, b) => a.path.localeCompare(b.path));
  }, []);

  const [selectedPath, setSelectedPath] = useState<string>(() => {
    return files.find((f) => f.path === 'Demos/DemoScenes.cs')?.path ?? files[0]?.path ?? '';
  });
  const [query, setQuery] = useState('');
  const [copied, setCopied] = useState(false);

  const filteredFiles = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return files;
    return files.filter((f) => f.path.toLowerCase().includes(q));
  }, [files, query]);

  const grouped = useMemo(() => {
    const map = new Map<string, FileEntry[]>();
    const order = [
      'Project Root',
      'Demos (All 17 Scenes + UI)',
      'Water Ocean Engine (html-water-effect)',
      'Sky Engine',
      'Core & Ephemeris',
      'Stars & Milky Way',
      'Framework (Vulkan 1.3 + SDL3 + ImGui)',
      'Shaders (GLSL #version 450)',
    ];
    for (const g of order) map.set(g, []);
    for (const f of filteredFiles) {
      if (!map.has(f.group)) map.set(f.group, []);
      map.get(f.group)!.push(f);
    }
    return Array.from(map.entries()).filter(([, list]) => list.length > 0);
  }, [filteredFiles]);

  const activeFile = files.find((f) => f.path === selectedPath) ?? filteredFiles[0];
  const totalLines = useMemo(() => files.reduce((acc, f) => acc + f.lines, 0), [files]);

  const handleCopy = async () => {
    if (!activeFile) return;
    await navigator.clipboard.writeText(activeFile.content);
    setCopied(true);
    setTimeout(() => setCopied(false), 1500);
  };

  return (
    <div className="min-h-screen bg-slate-950 text-slate-100 flex flex-col">
      <header className="border-b border-slate-800 bg-slate-900/70 px-6 py-4">
        <div className="max-w-[1600px] mx-auto flex flex-col lg:flex-row lg:items-center lg:justify-between gap-4">
          <div>
            <div className="flex items-center gap-2.5">
              <Layers className="w-5 h-5 text-sky-400" />
              <h1 className="text-lg font-semibold tracking-tight text-white">
                PmndrsSky — Single-Project C# + Vortice.Vulkan + SDL3 + ImGui + GLSL
              </h1>
            </div>
            <p className="text-xs text-slate-400 mt-1">
              Unified single-project (.csproj) rewrite of <span className="text-slate-200">pmndrs/sky</span>, <span className="text-slate-200">html-water-effect</span>, <span className="text-slate-200">webgpu-sky-atmosphere</span>, &amp; <span className="text-slate-200">hillaire-sky-webgpu</span> (All 19 Demos) on .NET 10, Vulkan 1.3, VMA, SDL3, ImGui.NET, and runtime GLSL.
            </p>
          </div>
          <div className="flex flex-wrap items-center gap-3 text-xs">
            <div className="flex items-center gap-2 bg-slate-950 border border-slate-800 rounded-md px-3 py-1.5 font-mono text-sky-300">
              <Terminal className="w-3.5 h-3.5 text-slate-400" />
              <span>dotnet run --project PmndrsSky.csproj</span>
            </div>
            <div className="text-slate-400 font-mono">
              {files.length} files · {totalLines.toLocaleString()} lines
            </div>
          </div>
        </div>
      </header>

      <section className="border-b border-slate-800/80 bg-slate-900/30 px-6 py-3">
        <div className="max-w-[1600px] mx-auto grid grid-cols-1 md:grid-cols-5 gap-2.5">
          {PIPELINE_STAGES.map((item) => (
            <div key={item.stage} className="rounded-md border border-slate-800/90 bg-slate-900/60 px-3 py-2">
              <div className="text-xs font-medium text-sky-300">{item.stage}</div>
              <div className="text-[11px] text-slate-400 mt-0.5 leading-snug">{item.detail}</div>
            </div>
          ))}
        </div>
      </section>

      <main className="flex-1 max-w-[1600px] w-full mx-auto grid grid-cols-1 lg:grid-cols-[320px_1fr] min-h-0">
        <aside className="border-r border-slate-800 bg-slate-900/30 flex flex-col max-h-[calc(100vh-170px)]">
          <div className="p-3 border-b border-slate-800">
            <div className="relative">
              <Search className="w-3.5 h-3.5 text-slate-500 absolute left-2.5 top-2.5" />
              <input
                type="text"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Filter C# / GLSL files..."
                className="w-full bg-slate-950 border border-slate-800 rounded-md pl-8 pr-3 py-1.5 text-xs text-slate-200 placeholder:text-slate-500 focus:outline-none focus:border-sky-500"
              />
            </div>
          </div>

          <div className="flex-1 overflow-y-auto p-2 space-y-4">
            {grouped.map(([groupName, groupFiles]) => (
              <div key={groupName}>
                <div className="flex items-center gap-1.5 px-2 py-1 text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                  <FolderTree className="w-3.5 h-3.5 text-slate-500" />
                  <span>{groupName}</span>
                  <span className="ml-auto text-slate-600">{groupFiles.length}</span>
                </div>
                <div className="mt-1 space-y-0.5">
                  {groupFiles.map((file) => {
                    const active = activeFile?.path === file.path;
                    return (
                      <button
                        key={file.path}
                        type="button"
                        onClick={() => setSelectedPath(file.path)}
                        className={`w-full text-left px-2.5 py-1.5 rounded text-xs font-mono flex items-center justify-between gap-2 transition-colors ${
                          active
                            ? 'bg-sky-500/15 text-sky-300 border border-sky-500/30'
                            : 'text-slate-300 hover:bg-slate-800/70 border border-transparent'
                        }`}
                      >
                        <span className="truncate">{file.path}</span>
                        <span className="text-[10px] text-slate-500 shrink-0">{file.lines}L</span>
                      </button>
                    );
                  })}
                </div>
              </div>
            ))}
          </div>
        </aside>

        <section className="flex flex-col min-w-0 max-h-[calc(100vh-170px)] bg-slate-950">
          {activeFile ? (
            <>
              <div className="flex items-center justify-between px-4 py-2.5 border-b border-slate-800 bg-slate-900/40">
                <div className="flex items-center gap-2 min-w-0">
                  <FileCode2 className="w-4 h-4 text-sky-400 shrink-0" />
                  <span className="text-xs font-mono text-slate-200 truncate">{activeFile.path}</span>
                  <span className="text-[11px] text-slate-500 font-mono shrink-0">({activeFile.lines} lines)</span>
                </div>
                <button
                  type="button"
                  onClick={handleCopy}
                  className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded border border-slate-700 bg-slate-900 hover:bg-slate-800 text-xs text-slate-200 transition-colors shrink-0"
                >
                  {copied ? <Check className="w-3.5 h-3.5 text-emerald-400" /> : <Copy className="w-3.5 h-3.5" />}
                  <span>{copied ? 'Copied' : 'Copy'}</span>
                </button>
              </div>
              <div className="flex-1 overflow-auto p-4">
                <pre className="text-xs font-mono leading-relaxed text-slate-200 whitespace-pre">
                  {activeFile.content}
                </pre>
              </div>
            </>
          ) : (
            <div className="p-8 text-sm text-slate-400">No files matched your filter.</div>
          )}
        </section>
      </main>
    </div>
  );
}
