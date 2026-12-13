// Copyright (c) Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using Vortice.ShaderCompiler;
using static Vortice.Vulkan.Vulkan;

namespace Vortice.Vulkan;

public sealed class ShaderCompilerHelper : IDisposable
{
    private readonly Compiler _compiler = new();
    private readonly string _shaderRoot;

    public ShaderCompilerHelper(string? shaderRoot = null)
    {
        _shaderRoot = shaderRoot ?? Path.Combine(AppContext.BaseDirectory, "Shaders");
    }

    public byte[] CompileGlslToSpirv(string relativePath, ShaderKind kind, params (string Key, string Value)[] defines)
    {
        string fullPath = Path.Combine(_shaderRoot, relativePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"GLSL shader not found: {fullPath}");

        CompilerOptions options = new()
        {
            SourceLanguage = SourceLanguage.GLSL,
            ShaderStage = kind,
            TargetEnv = TargetEnvironmentVersion.Vulkan_1_3,
            TargetSpv = SpirVVersion.Version_1_5,
            OptimizationLevel = OptimizationLevel.Performance
        };
        options.IncludeDirectories.Add(_shaderRoot);
        options.IncludeDirectories.Add(Path.GetDirectoryName(fullPath)!);

        foreach (var (key, value) in defines)
        {
            options.Defines.Add(new ShaderMacro(key, value));
        }

        string source = File.ReadAllText(fullPath);
        CompileResult result = _compiler.Compile(source, fullPath, options);
        if (result.Status != CompilationStatus.Success)
        {
            throw new InvalidOperationException($"Failed to compile GLSL shader '{relativePath}':\n{result.ErrorMessage}");
        }

        return result.Bytecode;
    }

    public VkShaderModule CreateShaderModule(GraphicsDevice device, string relativePath, ShaderKind kind, params (string Key, string Value)[] defines)
    {
        byte[] spirv = CompileGlslToSpirv(relativePath, kind, defines);
        device.CreateShaderModule(spirv, out VkShaderModule module).CheckResult();
        return module;
    }

    public void Dispose()
    {
        _compiler.Dispose();
    }
}
