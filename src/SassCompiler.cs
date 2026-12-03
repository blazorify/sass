using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Blazorify.Sass {
	public class SassCompiler {
		private readonly ILogger<SassCompiler> logger;

		private readonly String dartPath;

		private readonly String snapshotPath;

		private static String GetRuntimeID() {
			var os = OperatingSystem.IsWindows() ? "win"
				: OperatingSystem.IsLinux() ? "linux"
				: OperatingSystem.IsMacOS() ? "osx"
				: "unknown";

			var arch = RuntimeInformation.ProcessArchitecture switch {
				Architecture.X64 => "x64",
				Architecture.Arm64 => "arm64",
				Architecture.Arm => "arm",
				_ => "unknown"
			};

			return os == "unknown" || arch == "unknown" ? os : $"{os}-{arch}";
		}

		private static Boolean IsMuslRuntime() {
			if (!OperatingSystem.IsLinux()) {
				return false;
			}

			if (File.Exists("/etc/alpine-release")) {
				return true;
			}

			var muslLoaderPaths = new[] {
				"/lib/ld-musl-x86_64.so.1",
				"/lib/ld-musl-aarch64.so.1",
				"/lib/ld-musl-armhf.so.1",
			};

			foreach (var muslLoaderPath in muslLoaderPaths) {
				if (File.Exists(muslLoaderPath)) {
					return true;
				}
			}

			return false;
		}

		private static (String Dart, String Snapshot) FindDartSass() {
			var dart = OperatingSystem.IsWindows() ? "dart.exe" : "dart";
			var packaged = Path.Combine(AppContext.BaseDirectory, "runtimes", GetRuntimeID(), "native", "dart-sass", "src");

			// A runtime-specific build or publish copies the package's native files flat into the app folder.
			foreach (var directory in new[] { packaged, AppContext.BaseDirectory }) {
				if (File.Exists(Path.Combine(directory, dart))) {
					return (Path.Combine(directory, dart), Path.Combine(directory, "sass.snapshot"));
				}
			}

			return (Path.Combine(packaged, dart), Path.Combine(packaged, "sass.snapshot"));
		}

		public SassCompiler(
			ILogger<SassCompiler> logger
		) {
			this.logger = logger;

			if (IsMuslRuntime()) {
				throw new PlatformNotSupportedException(
					"Blazorify.Sass bundles glibc-based Linux Dart Sass binaries. musl-based distributions such as Alpine are not supported. Use a glibc-based .NET runtime image or precompile your CSS before startup."
				);
			}

			(this.dartPath, this.snapshotPath) = FindDartSass();

			if (!File.Exists(this.dartPath)) {
				this.logger.LogError("Could not find Dart Sass executable at: {dartPath}", this.dartPath);
			}
		}

		public String Compile(String scss) {
			return this.Compile(scss, new SassCompilerOptions());
		}

		public String Compile(String scss, SassCompilerOptions options) {
			return this.Compile(scss, options, CancellationToken.None);
		}

		public String Compile(String scss, SassCompilerOptions options, CancellationToken cancellationToken) {
			var directory = Directory.CreateTempSubdirectory("blazorify-sass-").FullName;
			var inputPath = Path.Combine(directory, "input.scss");
			var outputPath = Path.Combine(directory, "output.css");

			try {
				this.logger.LogDebug("[Compile] Write {size} to {tempScss}", scss.Length, inputPath);

				File.WriteAllText(inputPath, scss);

				this.CompileFile(inputPath, outputPath, options, cancellationToken);

				return File.ReadAllText(outputPath);
			} finally {
				Directory.Delete(directory, true);
			}
		}

		public void CompileFile(String inputPath, String outputPath, SassCompilerOptions options) {
			this.CompileFile(inputPath, outputPath, options, CancellationToken.None);
		}

		public void CompileFile(String inputPath, String outputPath, SassCompilerOptions options, CancellationToken cancellationToken) {
			if (options.Variables.Count == 0) {
				this.Run(inputPath, outputPath, options, [], cancellationToken);
				return;
			}

			var directory = Directory.CreateTempSubdirectory("blazorify-sass-").FullName;

			try {
				var module = new StringBuilder();

				foreach (var (name, value) in options.Variables) {
					module.Append('$').Append(name).Append(": ").Append(value).AppendLine(";");
				}

				File.WriteAllText(Path.Combine(directory, "_blazorify.scss"), module.ToString());

				this.Run(inputPath, outputPath, options, [directory], cancellationToken);
			} finally {
				Directory.Delete(directory, true);
			}
		}

		private void Run(String inputPath, String outputPath, SassCompilerOptions options, List<String> extraIncludePaths, CancellationToken cancellationToken) {
			var args = new List<String>() {
				this.snapshotPath,
				inputPath,
				outputPath
			};

			foreach (var includePath in extraIncludePaths.Concat(options.IncludePaths)) {
				args.Add($"--load-path={includePath}");
			}

			if (options.Style == "compressed") {
				args.Add("--style=compressed");
			}

			if (!options.SourceMap) {
				args.Add("--no-source-map");
			}

			if (options.Quiet) {
				args.Add("--quiet");
			}

			this.logger.LogDebug("[Compile] {dartPath} {sassArgs}", this.dartPath, String.Join(" ", args));

			cancellationToken.ThrowIfCancellationRequested();

			using var process = new Process {
				StartInfo = new ProcessStartInfo(this.dartPath, args) {
					RedirectStandardError = true,
					UseShellExecute = false,
					CreateNoWindow = true
				}
			};

			process.Start();

			// A stylesheet such as `@while true {}` never ends on its own, so cancelling has to kill Dart.
			using (cancellationToken.Register(() => process.Kill(true))) {
				var stderr = process.StandardError.ReadToEnd();
				process.WaitForExit();

				cancellationToken.ThrowIfCancellationRequested();

				if (process.ExitCode != 0) {
					throw new Exception($"SCSS compilation failed:\n{stderr}");
				}

				if (!String.IsNullOrWhiteSpace(stderr)) {
					this.logger.LogWarning("[Compile] {inputPath}:\n{sassWarnings}", inputPath, stderr);
				}
			}
		}
	}
}
