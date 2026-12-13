// Copyright (c) Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;
using static Vortice.Vulkan.Vulkan;

namespace Vortice.Vulkan;

public abstract class Application : IDisposable
{
    private bool _closeRequested = false;

    protected unsafe Application(int width = 1600, int height = 900)
    {
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            throw new PlatformNotSupportedException("SDL is not supported");
        }

        SDL_SetLogOutputFunction(&Log_SDL, 0);

        if (!SDL_Vulkan_LoadLibrary((byte*)null))
        {
            throw new PlatformNotSupportedException("SDL: Failed to init vulkan");
        }

        MainWindow = new Window(Name, width, height, WindowFlags.Resizable);
    }

    public abstract string Name { get; }
    public Window MainWindow { get; }
    protected bool IsMinimized { get; private set; }

    public virtual void Dispose()
    {
        MainWindow.Destroy();
        SDL_Quit();
    }

    protected virtual void Initialize() { }
    protected virtual void OnEvent(in SDL_Event evt) { }
    protected virtual void OnResize(int width, int height) { }
    protected virtual void OnTick(double deltaTimeSeconds, double totalTimeSeconds) { }

    public void RequestClose() => _closeRequested = true;

    public unsafe void Run()
    {
        Initialize();
        MainWindow.Show();

        long startTimestamp = Stopwatch.GetTimestamp();
        long prevTimestamp = startTimestamp;

        bool running = true;
        while (running && !_closeRequested)
        {
            SDL_Event evt;
            while (SDL_PollEvent(&evt))
            {
                OnEvent(evt);

                if (evt.type == (uint)SDL_EventType.SDL_EVENT_QUIT)
                {
                    running = false;
                    break;
                }

                if (evt.type == (uint)SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED && evt.window.windowID == MainWindow.Id)
                {
                    running = false;
                    break;
                }

                if (evt.type >= (uint)SDL_EventType.SDL_EVENT_WINDOW_FIRST &&
                    evt.type <= (uint)SDL_EventType.SDL_EVENT_WINDOW_LAST &&
                    evt.window.windowID == MainWindow.Id)
                {
                    HandleWindowEvent(evt);
                }
            }

            if (!running)
                break;

            long now = Stopwatch.GetTimestamp();
            double dt = (double)(now - prevTimestamp) / Stopwatch.Frequency;
            double total = (double)(now - startTimestamp) / Stopwatch.Frequency;
            prevTimestamp = now;

            if (!IsMinimized)
            {
                OnTick(Math.Min(dt, 0.1), total);
            }
            else
            {
                Thread.Sleep(16);
            }
        }
    }

    private void HandleWindowEvent(in SDL_Event evt)
    {
        switch (evt.window.type)
        {
            case SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED:
                IsMinimized = true;
                break;
            case SDL_EventType.SDL_EVENT_WINDOW_RESTORED:
                IsMinimized = false;
                break;
            case SDL_EventType.SDL_EVENT_WINDOW_RESIZED:
            case SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                IsMinimized = false;
                OnResize(evt.window.data1, evt.window.data2);
                break;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe void Log_SDL(nint _, int categoryInt, SDL_LogPriority priority, byte* messagePtr)
    {
        string? message = PtrToStringUTF8(messagePtr);
        if (priority >= SDL_LogPriority.SDL_LOG_PRIORITY_ERROR)
        {
            Log.Error($"[{priority}] SDL: {message}");
        }
        else
        {
            Log.Info($"[{priority}] SDL: {message}");
        }
    }
}
