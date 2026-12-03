using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Blazorify.Sass {
	public class SassWatcher : IDisposable {
		private readonly SassCompiler compiler;
		private readonly ILogger<SassWatcher> logger;

		private readonly List<FileSystemWatcher> watchers = [];
		private readonly List<Timer> debounceTimers = [];

		public SassWatcher(
			SassCompiler compiler,
			ILogger<SassWatcher> logger
		) {
			this.compiler = compiler;
			this.logger = logger;
		}

		/// <summary>
		/// Recompiles the entry file whenever an SCSS file changes in its folder or in one of the include paths.
		/// Call it once for each file to watch.
		/// </summary>
		public void Watch(String entryFile, String outputFile, SassCompilerOptions options) {
			var entry = Path.GetFullPath(entryFile);
			var output = Path.GetFullPath(outputFile);

			this.logger.LogInformation("[Watch] Watching: {Entry}", entry);

			var debounceTimer = new Timer(_ => {
				try {
					this.compiler.CompileFile(entry, output, options);
					this.logger.LogInformation("[OnChanged] Recompiled: {Output}", output);
				} catch (Exception ex) {
					this.logger.LogError(ex, "[OnChanged] Compilation failed");
				}
			});

			this.debounceTimers.Add(debounceTimer);

			// Sass ignores include paths that do not exist, but FileSystemWatcher throws on them.
			var directories = options.IncludePaths
				.Where(Directory.Exists)
				.Select(Path.GetFullPath)
				.Prepend(Path.GetDirectoryName(entry)!)
				.Select(Path.TrimEndingDirectorySeparator)
				.Distinct();

			foreach (var directory in directories) {
				var watcher = new FileSystemWatcher {
					Path = directory,
					Filter = "*.scss",
					IncludeSubdirectories = true,
					NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
				};

				watcher.Changed += OnChanged;
				watcher.Created += OnChanged;
				watcher.Deleted += OnChanged;
				watcher.Renamed += OnChanged;

				watcher.EnableRaisingEvents = true;

				this.watchers.Add(watcher);
			}

			void OnChanged(Object sender, FileSystemEventArgs e) {
				// Debounce 300ms
				debounceTimer.Change(300, Timeout.Infinite);
			}
		}

		public void Dispose() {
			foreach (var watcher in this.watchers) {
				watcher.Dispose();
			}

			foreach (var debounceTimer in this.debounceTimers) {
				debounceTimer.Dispose();
			}
		}
	}
}
