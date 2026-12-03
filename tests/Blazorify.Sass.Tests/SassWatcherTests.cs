using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Blazorify.Sass.Tests {
	public class SassWatcherTests {
		[Fact]
		public void Watch_RecompilesWhenPartialChanges() {
			using var temp = new TempDirectory();
			temp.Write("_colors.scss", "$accent: red;");
			var input = temp.Write("site.scss", "@use \"colors\"; a { color: colors.$accent; }");
			var output = temp.Combine("site.css");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			using var watcher = new SassWatcher(compiler, NullLogger<SassWatcher>.Instance);

			watcher.Watch(input, output, new SassCompilerOptions());
			temp.Write("_colors.scss", "$accent: green;");

			Assert.Contains("color: green;", Eventually.ReadWhen(output, css => css.Contains("green")));
		}

		[Fact]
		public void Watch_RecompilesWhenPartialInSubdirectoryChanges() {
			using var temp = new TempDirectory();
			temp.Write("theme/_colors.scss", "$accent: red;");
			var input = temp.Write("site.scss", "@use \"theme/colors\"; a { color: colors.$accent; }");
			var output = temp.Combine("site.css");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			using var watcher = new SassWatcher(compiler, NullLogger<SassWatcher>.Instance);

			watcher.Watch(input, output, new SassCompilerOptions());
			temp.Write("theme/_colors.scss", "$accent: green;");

			Assert.Contains("color: green;", Eventually.ReadWhen(output, css => css.Contains("green")));
		}

		/// <summary>
		/// An app that registers a site and an admin stylesheet gets both recompiled, even when they change at the same moment.
		/// </summary>
		[Fact]
		public void Watch_SeveralFiles_RecompilesEachOne() {
			using var temp = new TempDirectory();
			var site = temp.Write("site/site.scss", "a { color: red; }");
			var admin = temp.Write("admin/admin.scss", "a { color: red; }");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			using var watcher = new SassWatcher(compiler, NullLogger<SassWatcher>.Instance);

			watcher.Watch(site, temp.Combine("site/site.css"), new SassCompilerOptions());
			watcher.Watch(admin, temp.Combine("admin/admin.css"), new SassCompilerOptions());
			temp.Write("site/site.scss", "a { color: green; }");
			temp.Write("admin/admin.scss", "a { color: blue; }");

			Assert.Contains("color: green;", Eventually.ReadWhen(temp.Combine("site/site.css"), css => css.Contains("green")));
			Assert.Contains("color: blue;", Eventually.ReadWhen(temp.Combine("admin/admin.css"), css => css.Contains("blue")));
		}

		/// <summary>
		/// A theme shared between projects sits outside the stylesheet's own folder and is reached through an include path.
		/// </summary>
		[Fact]
		public void Watch_RecompilesWhenPartialInIncludePathChanges() {
			using var temp = new TempDirectory();
			temp.Write("shared/_colors.scss", "$accent: red;");
			var input = temp.Write("app/site.scss", "@use \"colors\"; a { color: colors.$accent; }");
			var output = temp.Combine("app/site.css");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			using var watcher = new SassWatcher(compiler, NullLogger<SassWatcher>.Instance);

			watcher.Watch(input, output, new SassCompilerOptions { IncludePaths = [temp.Combine("shared")] });
			temp.Write("shared/_colors.scss", "$accent: green;");

			Assert.Contains("color: green;", Eventually.ReadWhen(output, css => css.Contains("green")));
		}

		/// <summary>
		/// Sass ignores an include path that does not exist, so watching must not fail on one either.
		/// </summary>
		[Fact]
		public void Watch_MissingIncludePath_StillRecompiles() {
			using var temp = new TempDirectory();
			var input = temp.Write("site.scss", "a { color: red; }");
			var output = temp.Combine("site.css");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			using var watcher = new SassWatcher(compiler, NullLogger<SassWatcher>.Instance);

			watcher.Watch(input, output, new SassCompilerOptions { IncludePaths = [temp.Combine("missing")] });
			temp.Write("site.scss", "a { color: green; }");

			Assert.Contains("color: green;", Eventually.ReadWhen(output, css => css.Contains("green")));
		}

		[Fact]
		public void Watch_LogsACompileErrorAndKeepsRecompiling() {
			using var temp = new TempDirectory();
			var input = temp.Write("site.scss", "a { color: red; }");
			var output = temp.Combine("site.css");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			var logger = new ListLogger<SassWatcher>();
			using var watcher = new SassWatcher(compiler, logger);

			watcher.Watch(input, output, new SassCompilerOptions());
			temp.Write("site.scss", "a { color: ; }");
			Thread.Sleep(2000);
			temp.Write("site.scss", "a { color: green; }");

			Assert.Contains("color: green;", Eventually.ReadWhen(output, css => css.Contains("green")));
			Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Exception!.Message.Contains("Expected expression"));
		}

		/// <summary>
		/// Shutting the app down ends every watch, not only the last one started.
		/// </summary>
		[Fact]
		public void Dispose_SeveralFiles_StopsRecompiling() {
			using var temp = new TempDirectory();
			var site = temp.Write("site/site.scss", "a { color: red; }");
			var admin = temp.Write("admin/admin.scss", "a { color: red; }");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			var watcher = new SassWatcher(compiler, NullLogger<SassWatcher>.Instance);

			watcher.Watch(site, temp.Combine("site/site.css"), new SassCompilerOptions());
			watcher.Watch(admin, temp.Combine("admin/admin.css"), new SassCompilerOptions());
			watcher.Dispose();
			temp.Write("site/site.scss", "a { color: green; }");
			temp.Write("admin/admin.scss", "a { color: green; }");
			Thread.Sleep(2000);

			Assert.False(File.Exists(temp.Combine("site/site.css")));
			Assert.False(File.Exists(temp.Combine("admin/admin.css")));
		}

		[Fact]
		public void Dispose_StopsRecompiling() {
			using var temp = new TempDirectory();
			var input = temp.Write("site.scss", "a { color: red; }");
			var output = temp.Combine("site.css");
			var compiler = new SassCompiler(NullLogger<SassCompiler>.Instance);
			var watcher = new SassWatcher(compiler, NullLogger<SassWatcher>.Instance);

			watcher.Watch(input, output, new SassCompilerOptions());
			watcher.Dispose();
			temp.Write("site.scss", "a { color: green; }");
			Thread.Sleep(2000);

			Assert.False(File.Exists(output));
		}
	}
}
