using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Blazorify.Sass.Tests {
	public class SassCompilerTests {
		private readonly SassCompiler compiler = new(NullLogger<SassCompiler>.Instance);

		[Fact]
		public void Compile_FlattensNestedRules() {
			var css = this.compiler.Compile(".card { .title { color: red; } }");

			Assert.Contains(".card .title", css);
			Assert.Contains("color: red;", css);
		}

		[Fact]
		public void Compile_CompressedStyle_StripsWhitespace() {
			var css = this.compiler.Compile(".card { color: red; }", new SassCompilerOptions { Style = "compressed" });

			Assert.Equal(".card{color:red}", css.Trim());
		}

		[Fact]
		public void Compile_InvalidScss_ThrowsWithSassError() {
			var exception = Assert.Throws<Exception>(() => this.compiler.Compile(".card { color: ; }"));

			Assert.Contains("SCSS compilation failed", exception.Message);
			Assert.Contains("Expected expression", exception.Message);
		}

		[Fact]
		public void Compile_NotQuiet_LogsSassWarnings() {
			var logger = new ListLogger<SassCompiler>();
			var compiler = new SassCompiler(logger);

			compiler.Compile("@warn \"check the palette\"; a { color: red; }", new SassCompilerOptions { Quiet = false });

			Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("check the palette"));
		}

		[Fact]
		public void Compile_Quiet_LogsNoSassWarnings() {
			var logger = new ListLogger<SassCompiler>();
			var compiler = new SassCompiler(logger);

			compiler.Compile("@warn \"check the palette\"; a { color: red; }", new SassCompilerOptions { Quiet = true });

			Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("check the palette"));
		}

		[Fact]
		public void CompileFile_WritesOutputFile() {
			using var temp = new TempDirectory();
			var input = temp.Write("site.scss", "$brand: #336699; a { color: $brand; }");
			var output = temp.Combine("site.css");

			this.compiler.CompileFile(input, output, new SassCompilerOptions());

			Assert.Contains("color: #336699;", File.ReadAllText(output));
		}

		[Fact]
		public void CompileFile_ResolvesUseFromIncludePaths() {
			using var temp = new TempDirectory();
			temp.Write("lib/_theme.scss", "$accent: blue;");
			var input = temp.Write("app/site.scss", "@use \"theme\"; a { color: theme.$accent; }");
			var output = temp.Combine("app/site.css");

			this.compiler.CompileFile(input, output, new SassCompilerOptions { IncludePaths = [temp.Combine("lib")] });

			Assert.Contains("color: blue;", File.ReadAllText(output));
		}

		[Fact]
		public void Compile_Variables_AreAvailableAsAModule() {
			var options = new SassCompilerOptions { Variables = { ["brand"] = "#336699", ["gap"] = "12px * 2" } };

			var css = this.compiler.Compile("@use \"blazorify\" as v; a { color: v.$brand; margin: v.$gap; }", options);

			Assert.Contains("color: #336699;", css);
			Assert.Contains("margin: 24px;", css);
		}

		// A removal frees a slot in a plain Dictionary that the next Add reuses, putting "derived" before "base".
		[Fact]
		public void Compile_Variables_AreDeclaredInTheOrderAdded() {
			var options = new SassCompilerOptions();
			options.Variables.Add("dropped", "0");
			options.Variables.Add("base", "1px");
			options.Variables.Remove("dropped");
			options.Variables.Add("derived", "$base * 2");

			var css = this.compiler.Compile("@use \"blazorify\" as v; a { border-width: v.$derived; }", options);

			Assert.Contains("border-width: 2px;", css);
		}

		[Fact]
		public void CompileFile_Variables_ConfigureALibrary() {
			using var temp = new TempDirectory();
			temp.Write("lib/_theme.scss", "$accent: red !default; a { color: $accent; }");
			var input = temp.Write("app/site.scss", "@use \"blazorify\" as v; @use \"theme\" with ($accent: v.$accent);");
			var output = temp.Combine("app/site.css");

			this.compiler.CompileFile(input, output, new SassCompilerOptions { IncludePaths = [temp.Combine("lib")], Variables = { ["accent"] = "blue" } });

			Assert.Contains("color: blue;", File.ReadAllText(output));
		}

		/// <summary>
		/// Linux and macOS allow quotes in folder names, so a project can live under one.
		/// </summary>
		[Fact]
		public void CompileFile_PathWithQuotes_Compiles() {
			Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not allow quotes in paths.");

			using var temp = new TempDirectory();
			temp.Write("my \"lib\"/_theme.scss", "$accent: blue;");
			var input = temp.Write("my \"app\"/site.scss", "@use \"theme\"; a { color: theme.$accent; }");
			var output = temp.Combine("my \"app\"/site.css");

			this.compiler.CompileFile(input, output, new SassCompilerOptions { IncludePaths = [temp.Combine("my \"lib\"")] });

			Assert.Contains("color: blue;", File.ReadAllText(output));
		}

		/// <summary>
		/// Windows folder paths often end in a backslash, AppContext.BaseDirectory among them. The options after one must still apply.
		/// </summary>
		[Fact]
		public void Compile_IncludePathWithTrailingBackslash_KeepsTheOtherOptions() {
			var options = new SassCompilerOptions { IncludePaths = ["styles\\"], Style = "compressed" };

			var css = this.compiler.Compile(".card { color: red; }", options);

			Assert.Equal(".card{color:red}", css.Trim());
		}

		[Fact]
		public void CompileFile_SourceMapEnabled_WritesMap() {
			using var temp = new TempDirectory();
			var input = temp.Write("site.scss", "a { color: red; }");
			var output = temp.Combine("site.css");

			this.compiler.CompileFile(input, output, new SassCompilerOptions { SourceMap = true });

			Assert.True(File.Exists(output + ".map"));
		}

		[Fact]
		public void CompileFile_SourceMapDisabled_WritesNoMap() {
			using var temp = new TempDirectory();
			var input = temp.Write("site.scss", "a { color: red; }");
			var output = temp.Combine("site.css");

			this.compiler.CompileFile(input, output, new SassCompilerOptions());

			Assert.True(File.Exists(output));
			Assert.False(File.Exists(output + ".map"));
		}

		[Fact]
		public void CompileFile_RunawayCompileCancelled_KillsDartAndThrows() {
			using var temp = new TempDirectory();
			var input = temp.Write("runaway.scss", "@while true {} a { color: red; }");
			var output = temp.Combine("runaway.css");
			using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
			var stopwatch = Stopwatch.StartNew();

			Assert.ThrowsAny<OperationCanceledException>(() => this.compiler.CompileFile(input, output, new SassCompilerOptions(), cancellation.Token));

			Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15));

			if (!OperatingSystem.IsWindows()) {
				Assert.DoesNotContain(input, RunningCommandLines());
			}
		}

		[Fact]
		public void Compile_WithToken_Compiles() {
			using var cancellation = new CancellationTokenSource();

			var css = this.compiler.Compile(".card { color: red; }", new SassCompilerOptions { Style = "compressed" }, cancellation.Token);

			Assert.Equal(".card{color:red}", css.Trim());
		}

		private static String RunningCommandLines() {
			using var ps = Process.Start(new ProcessStartInfo("ps", ["-A", "-o", "args="]) {
				RedirectStandardOutput = true
			})!;
			var lines = ps.StandardOutput.ReadToEnd();
			ps.WaitForExit();

			return lines;
		}
	}
}
