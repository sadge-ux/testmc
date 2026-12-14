import queue
import threading
import tkinter as tk
from tkinter import filedialog, scrolledtext

from .cli import convert


def run():
    root = tk.Tk()
    root.title("GMod → s&box")
    fields = {}
    messages = queue.Queue()

    def row(n, key, label, pickers):
        tk.Label(root, text=label, anchor="w").grid(row=n, column=0, sticky="w", padx=8, pady=4)
        var = fields[key] = tk.StringVar()
        tk.Entry(root, textvariable=var, width=60).grid(row=n, column=1, sticky="we")
        box = tk.Frame(root)
        box.grid(row=n, column=2, padx=8)
        for text, fn in pickers:
            tk.Button(box, text=text, command=lambda fn=fn: var.set(fn() or var.get())).pack(side="left")

    gma = lambda: filedialog.askopenfilename(filetypes=[("Addon GMA", "*.gma")])
    row(0, "addon", "Addon GMod", [("Folder", filedialog.askdirectory), (".gma", gma)])
    row(1, "project", "Projekt s&box", [("Folder", filedialog.askdirectory)])
    row(2, "gmod", "GarrysMod (opcjonalnie)", [("Folder", filedialog.askdirectory)])
    log = scrolledtext.ScrolledText(root, width=100, height=22)
    log.grid(row=4, column=0, columnspan=3, padx=8, pady=8, sticky="nsew")
    root.columnconfigure(1, weight=1)
    root.rowconfigure(4, weight=1)

    def start():
        addon, project, gmod = (fields[k].get().strip() for k in ("addon", "project", "gmod"))
        if not addon or not project:
            messages.put("Wybierz addon i projekt.")
            return
        button.config(state="disabled")

        def work():
            try:
                convert(addon, project, gmod or None, emit=messages.put)
            except Exception as e:
                messages.put(f"Błąd: {e}")
            messages.put(None)

        threading.Thread(target=work, daemon=True).start()

    button = tk.Button(root, text="Konwertuj", command=start)
    button.grid(row=3, column=0, columnspan=3, pady=6)

    def poll():
        while not messages.empty():
            msg = messages.get()
            if msg is None:
                button.config(state="normal")
            else:
                log.insert("end", msg + "\n")
                log.see("end")
        root.after(100, poll)

    poll()
    root.mainloop()
