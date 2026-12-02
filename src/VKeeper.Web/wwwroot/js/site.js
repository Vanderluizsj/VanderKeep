// Progressive enhancement: prevent accidental duplicate submissions on valid POST forms
// while preserving browser back/forward cache (bfcache) usability.
document.addEventListener("submit", function (event) {
  if (event.defaultPrevented) {
    return;
  }

  const form = event.target;
  if (!(form instanceof HTMLFormElement)) {
    return;
  }

  if (form.method.toLowerCase() !== "post") {
    return;
  }

  if (form.dataset.vkeeperSubmitting === "true") {
    event.preventDefault();
    return;
  }

  if (window.jQuery && typeof window.jQuery(form).valid === "function" && !window.jQuery(form).valid()) {
    return;
  }

  form.dataset.vkeeperSubmitting = "true";

  // Defer disabling submit buttons to the next tick so the browser still includes
  // the clicked submit button's name/value pair in the POST payload.
  const submitButtons = form.querySelectorAll('button[type="submit"], input[type="submit"]');
  window.setTimeout(function () {
    submitButtons.forEach(function (button) {
      if (!button.disabled) {
        button.dataset.vkeeperDisabled = "true";
        button.disabled = true;
      }
    });
  }, 0);
});

window.addEventListener("pageshow", function () {
  document.querySelectorAll('form[data-vkeeper-submitting="true"]').forEach(function (form) {
    delete form.dataset.vkeeperSubmitting;
  });

  document.querySelectorAll('[data-vkeeper-disabled="true"]').forEach(function (button) {
    button.disabled = false;
    delete button.dataset.vkeeperDisabled;
  });
});

// Progressive enhancement: carry the e-mail typed on Login into ForgotPassword via sessionStorage
// without exposing PII in query strings or browser history.
(function () {
  const storageKey = "vkeeper.pendingResetEmail";

  document.addEventListener("click", function (event) {
    const target = event.target instanceof Element
      ? event.target.closest("[data-vkeeper-forgot-link]")
      : null;

    if (!target) {
      return;
    }

    const form = target.closest("form");
    const emailInput = form ? form.querySelector('input[name="Email"]') : null;
    if (!(emailInput instanceof HTMLInputElement)) {
      return;
    }

    const emailValue = emailInput.value.trim();
    try {
      if (emailValue.length > 0) {
        window.sessionStorage.setItem(storageKey, emailValue);
      } else {
        window.sessionStorage.removeItem(storageKey);
      }
    } catch {
      // Ignore storage access errors in restricted browsing modes.
    }
  });

  document.addEventListener("DOMContentLoaded", function () {
    const forgotEmailInput = document.querySelector("input[data-vkeeper-forgot-email]");
    if (!(forgotEmailInput instanceof HTMLInputElement)) {
      return;
    }

    let pendingEmail = null;
    try {
      pendingEmail = window.sessionStorage.getItem(storageKey);
      window.sessionStorage.removeItem(storageKey);
    } catch {
      return;
    }

    if (pendingEmail && forgotEmailInput.value.trim().length === 0) {
      forgotEmailInput.value = pendingEmail;
      const notice = document.getElementById("prefilledEmailNotice");
      if (notice) {
        notice.classList.remove("d-none");
      }
    }
  });
})();

// Google Keep-style sidebar toggle, quick-note composer, and live color/pattern preview.
(function () {
  const sidebarKey = "vkeeper.sidebarCollapsed";

  function applySurfacePreview(container) {
    const colorInput = container.querySelector('input[name="Color"]:checked');
    const patternInput = container.querySelector('input[name="BackgroundPattern"]:checked');

    Array.from(container.classList).forEach(function (cls) {
      if (cls.startsWith("note-color-") || cls.startsWith("note-pattern-")) {
        container.classList.remove(cls);
      }
    });

    const colorClass = colorInput ? colorInput.dataset.vkeeperColorClass : "note-color-default";
    const patternClass = patternInput ? patternInput.dataset.vkeeperPatternClass : "note-pattern-none";
    if (colorClass) {
      container.classList.add(colorClass);
    }
    if (patternClass) {
      container.classList.add(patternClass);
    }
  }

  document.addEventListener("DOMContentLoaded", function () {
    const shell = document.querySelector(".vk-shell");
    const toggleBtn = document.querySelector("[data-vkeeper-sidebar-toggle]");

    if (shell && toggleBtn) {
      try {
        if (window.localStorage.getItem(sidebarKey) === "true") {
          shell.classList.add("vk-sidebar-collapsed");
          toggleBtn.setAttribute("aria-expanded", "false");
        }
      } catch {
        // Ignore storage restrictions.
      }

      toggleBtn.addEventListener("click", function () {
        const collapsed = shell.classList.toggle("vk-sidebar-collapsed");
        toggleBtn.setAttribute("aria-expanded", collapsed ? "false" : "true");
        try {
          window.localStorage.setItem(sidebarKey, collapsed ? "true" : "false");
        } catch {
          // Ignore storage restrictions.
        }
      });
    }

    // Quick note composer expand/collapse
    const quickTriggerWrap = document.querySelector("[data-vkeeper-quick-trigger-wrap]");
    const quickOpenButtons = document.querySelectorAll("[data-vkeeper-quick-open]");
    const quickFormWrap = document.querySelector("[data-vkeeper-quick-form]");
    const quickClose = document.querySelector("[data-vkeeper-quick-close]");

    if (quickTriggerWrap && quickOpenButtons.length > 0 && quickFormWrap) {
      let lastQuickOpener = null;

      const openQuickNote = function (opener) {
        lastQuickOpener = opener;
        quickTriggerWrap.classList.add("d-none");
        quickFormWrap.classList.remove("d-none");
        const titleInput = quickFormWrap.querySelector('input[name="Title"]');
        if (titleInput instanceof HTMLInputElement) {
          titleInput.focus();
        }
      };

      const closeQuickNote = function () {
        quickFormWrap.classList.add("d-none");
        quickTriggerWrap.classList.remove("d-none");
        const focusTarget = lastQuickOpener instanceof HTMLElement ? lastQuickOpener : quickOpenButtons[0];
        if (focusTarget instanceof HTMLElement) {
          focusTarget.focus();
        }
      };

      quickOpenButtons.forEach(function (button) {
        button.addEventListener("click", function () {
          openQuickNote(button);
        });
      });

      if (quickClose) {
        quickClose.addEventListener("click", closeQuickNote);
      }

      quickFormWrap.addEventListener("keydown", function (event) {
        if (event.key === "Escape") {
          closeQuickNote();
        }
      });
    }

    // Live appearance preview in note forms and quick composer
    document.querySelectorAll("[data-vkeeper-appearance-preview]").forEach(function (container) {
      container.addEventListener("change", function (event) {
        const target = event.target;
        if (target instanceof HTMLInputElement && (target.name === "Color" || target.name === "BackgroundPattern")) {
          applySurfacePreview(container);
        }
      });
    });

    // Drag & drop + keyboard reordering for note grids
    initNoteReordering();

    // Checklist editor (Create/Edit) and live checkbox toggle (Cards/Details)
    initChecklistEditor();
    initChecklistToggle();
  });

  let sharedFeedbackTimer = null;

  function showLiveFeedback(message, isError) {
    const feedbackEl = document.querySelector("[data-vkeeper-reorder-feedback]");
    if (!feedbackEl) {
      return;
    }

    feedbackEl.textContent = message;
    feedbackEl.classList.toggle("text-danger", Boolean(isError));
    feedbackEl.classList.toggle("text-success", !isError);

    if (sharedFeedbackTimer) {
      window.clearTimeout(sharedFeedbackTimer);
    }

    if (message) {
      sharedFeedbackTimer = window.setTimeout(function () {
        feedbackEl.textContent = "";
        feedbackEl.classList.remove("text-danger", "text-success");
        sharedFeedbackTimer = null;
      }, 2500);
    }
  }

  function initNoteReordering() {
    const grids = document.querySelectorAll('[data-vkeeper-sortable="true"]');
    if (grids.length === 0) {
      return;
    }

    const tokenInput = document.querySelector('#vkReorderAntiforgeryForm input[name="__RequestVerificationToken"]');

    function getOrderedIds(grid) {
      return Array.from(grid.children)
        .filter(function (el) {
          return el instanceof HTMLElement && el.dataset.vkeeperNoteId;
        })
        .map(function (el) {
          return el.dataset.vkeeperNoteId;
        });
    }

    function restoreOrder(grid, snapshot, focusNoteId) {
      snapshot.forEach(function (el) {
        grid.appendChild(el);
      });

      if (focusNoteId) {
        const handle = grid.querySelector('[data-vkeeper-note-id="' + focusNoteId + '"] [data-vkeeper-drag-handle]');
        if (handle instanceof HTMLElement) {
          handle.focus();
        }
      }
    }

    function idsEqual(a, b) {
      return a.length === b.length && a.every(function (id, idx) { return id === b[idx]; });
    }

    grids.forEach(function (grid) {
      let draggedItem = null;
      let wasDropped = false;
      let lastCommittedSnapshot = Array.from(grid.children);
      let lastCommittedIds = getOrderedIds(grid);
      let inFlight = false;
      let pendingSave = false;
      let keyboardDebounceTimer = null;
      let lastFocusedNoteId = null;
      let lastPointerTarget = null;

      grid.addEventListener("pointerdown", function (event) {
        lastPointerTarget = event.target instanceof Element ? event.target : null;
      });

      async function flushSave() {
        if (inFlight) {
          pendingSave = true;
          return;
        }

        const currentIds = getOrderedIds(grid);
        if (idsEqual(currentIds, lastCommittedIds)) {
          pendingSave = false;
          return;
        }

        const reorderUrl = grid.dataset.vkeeperReorderUrl;
        const csrfToken = tokenInput instanceof HTMLInputElement ? tokenInput.value : "";
        if (!reorderUrl || !csrfToken) {
          restoreOrder(grid, lastCommittedSnapshot, lastFocusedNoteId);
          showLiveFeedback("Não foi possível validar a segurança da ordenação.", true);
          return;
        }

        inFlight = true;
        pendingSave = false;
        const sentSnapshot = Array.from(grid.children);
        const sentIds = currentIds.slice();

        try {
          const response = await window.fetch(reorderUrl, {
            method: "POST",
            credentials: "same-origin",
            headers: {
              "Content-Type": "application/json",
              "Accept": "application/json",
              "X-Requested-With": "XMLHttpRequest",
              "RequestVerificationToken": csrfToken
            },
            body: JSON.stringify({
              orderedNoteIds: sentIds,
              isPinnedGroup: grid.dataset.vkeeperPinnedGroup === "true",
              isArchivedView: grid.dataset.vkeeperArchivedView === "true"
            })
          });

          const contentType = response.headers.get("content-type") || "";
          const isAuthExpired = response.status === 401 || response.redirected;
          const isValidJsonSuccess = response.ok && !response.redirected && contentType.toLowerCase().includes("application/json");

          if (!isValidJsonSuccess) {
            if (!pendingSave) {
              restoreOrder(grid, lastCommittedSnapshot, lastFocusedNoteId);
            }
            showLiveFeedback(
              isAuthExpired
                ? "Sessão expirada. Faça login novamente."
                : "Não foi possível salvar a nova ordem.",
              true);
          } else {
            lastCommittedSnapshot = sentSnapshot;
            lastCommittedIds = sentIds;
            showLiveFeedback("Ordem salva.", false);
          }
        } catch {
          if (!pendingSave) {
            restoreOrder(grid, lastCommittedSnapshot, lastFocusedNoteId);
          }
          showLiveFeedback("Erro de conexão ao salvar a ordem.", true);
        } finally {
          inFlight = false;
          if (pendingSave) {
            flushSave();
          }
        }
      }

      grid.addEventListener("dragstart", function (event) {
        const originTarget = lastPointerTarget || (event.target instanceof Element ? event.target : null);
        lastPointerTarget = null;
        if (!originTarget) {
          return;
        }

        if (originTarget.closest(".note-card-actions, .vk-checklist-card-list, input, textarea, select, button:not([data-vkeeper-drag-handle])")) {
          event.preventDefault();
          return;
        }

        const item = originTarget.closest("[data-vkeeper-note-id]");
        if (!(item instanceof HTMLElement) || item.parentElement !== grid) {
          return;
        }

        draggedItem = item;
        wasDropped = false;
        lastFocusedNoteId = null;

        item.classList.add("vk-dragging");
        if (event.dataTransfer) {
          event.dataTransfer.effectAllowed = "move";
          event.dataTransfer.setData("text/plain", item.dataset.vkeeperNoteId || "");
        }
      });

      grid.addEventListener("dragover", function (event) {
        if (!draggedItem || draggedItem.parentElement !== grid) {
          return;
        }

        event.preventDefault();
        if (event.dataTransfer) {
          event.dataTransfer.dropEffect = "move";
        }

        const target = event.target instanceof Element
          ? event.target.closest("[data-vkeeper-note-id]")
          : null;

        if (!(target instanceof HTMLElement) || target === draggedItem || target.parentElement !== grid) {
          return;
        }

        grid.querySelectorAll(".vk-drag-over").forEach(function (el) {
          if (el !== target) {
            el.classList.remove("vk-drag-over");
          }
        });
        target.classList.add("vk-drag-over");

        const rect = target.getBoundingClientRect();
        const midY = rect.top + rect.height / 2;
        const midX = rect.left + rect.width / 2;
        const insertBefore = event.clientY < midY - rect.height * 0.25 ||
          (Math.abs(event.clientY - midY) <= rect.height * 0.25 && event.clientX < midX);

        if (insertBefore) {
          grid.insertBefore(draggedItem, target);
        } else {
          grid.insertBefore(draggedItem, target.nextElementSibling);
        }
      });

      grid.addEventListener("drop", function (event) {
        if (!draggedItem || draggedItem.parentElement !== grid) {
          return;
        }

        event.preventDefault();
        wasDropped = true;
      });

      grid.addEventListener("dragend", function () {
        if (!draggedItem) {
          return;
        }

        draggedItem.classList.remove("vk-dragging");
        grid.querySelectorAll(".vk-drag-over").forEach(function (el) {
          el.classList.remove("vk-drag-over");
        });

        const droppedInGrid = wasDropped;
        draggedItem = null;
        wasDropped = false;

        if (!droppedInGrid) {
          restoreOrder(grid, lastCommittedSnapshot, null);
          return;
        }

        flushSave();
      });

      grid.addEventListener("keydown", function (event) {
        const handle = event.target instanceof Element
          ? event.target.closest("[data-vkeeper-drag-handle]")
          : null;
        if (!handle) {
          return;
        }

        const item = handle.closest("[data-vkeeper-note-id]");
        if (!(item instanceof HTMLElement) || item.parentElement !== grid) {
          return;
        }

        if (event.key !== "ArrowLeft" && event.key !== "ArrowUp" && event.key !== "ArrowRight" && event.key !== "ArrowDown") {
          return;
        }

        event.preventDefault();
        lastFocusedNoteId = item.dataset.vkeeperNoteId || null;

        if (event.key === "ArrowLeft" || event.key === "ArrowUp") {
          const prev = item.previousElementSibling;
          if (prev) {
            grid.insertBefore(item, prev);
          }
        } else {
          const next = item.nextElementSibling;
          if (next) {
            grid.insertBefore(item, next.nextElementSibling);
          }
        }

        if (handle instanceof HTMLElement) {
          handle.focus();
        }

        if (keyboardDebounceTimer) {
          window.clearTimeout(keyboardDebounceTimer);
        }

        keyboardDebounceTimer = window.setTimeout(function () {
          keyboardDebounceTimer = null;
          flushSave();
        }, 180);
      });
    });
  }

  function initChecklistEditor() {
    const typeRadios = document.querySelectorAll("[data-vkeeper-note-type-radio]");
    const textPanel = document.querySelector('[data-vkeeper-type-panel="Text"]');
    const checklistPanel = document.querySelector('[data-vkeeper-type-panel="Checklist"]');

    if (typeRadios.length > 0 && textPanel && checklistPanel) {
      const syncTypePanels = function () {
        const selected = document.querySelector("[data-vkeeper-note-type-radio]:checked");
        const isChecklist = selected instanceof HTMLInputElement && selected.value === "Checklist";
        textPanel.classList.toggle("d-none", isChecklist);
        checklistPanel.classList.toggle("d-none", !isChecklist);
      };

      typeRadios.forEach(function (radio) {
        radio.addEventListener("change", syncTypePanels);
      });
      syncTypePanels();
    }

    const editor = document.querySelector("[data-vkeeper-checklist-editor]");
    if (!(editor instanceof HTMLElement)) {
      return;
    }

    const rowsContainer = editor.querySelector("[data-vkeeper-checklist-rows]");
    const addButton = editor.querySelector("[data-vkeeper-checklist-add]");
    const maxItems = parseInt(editor.dataset.maxItems || "100", 10);

    if (!(rowsContainer instanceof HTMLElement) || !(addButton instanceof HTMLButtonElement)) {
      return;
    }

    function reindexRows() {
      const rows = rowsContainer.querySelectorAll("[data-vkeeper-checklist-row]");
      rows.forEach(function (row, index) {
        const checkbox = row.querySelector('input[type="checkbox"]');
        const textInput = row.querySelector('input[type="text"]');
        const removeBtn = row.querySelector("[data-vkeeper-checklist-remove]");
        if (checkbox instanceof HTMLInputElement) {
          checkbox.name = "ChecklistItems[" + index + "].IsChecked";
          checkbox.setAttribute("aria-label", "Marcar item " + (index + 1) + " como concluído");
        }
        if (textInput instanceof HTMLInputElement) {
          textInput.name = "ChecklistItems[" + index + "].Text";
          textInput.setAttribute("aria-label", "Texto do item " + (index + 1));
        }
        if (removeBtn instanceof HTMLButtonElement) {
          removeBtn.title = "Remover item " + (index + 1);
          removeBtn.setAttribute("aria-label", "Remover item " + (index + 1));
        }
      });

      addButton.disabled = rows.length >= maxItems;
    }

    function createRowElement() {
      const wrapper = document.createElement("div");
      wrapper.setAttribute("data-vkeeper-checklist-row", "");

      const row = document.createElement("div");
      row.className = "input-group input-group-sm vk-checklist-row";

      const checkWrap = document.createElement("div");
      checkWrap.className = "input-group-text bg-white";

      const checkbox = document.createElement("input");
      checkbox.type = "checkbox";
      checkbox.className = "form-check-input mt-0";
      checkbox.value = "true";
      checkWrap.appendChild(checkbox);

      const textInput = document.createElement("input");
      textInput.type = "text";
      textInput.className = "form-control";
      textInput.maxLength = 250;
      textInput.placeholder = "Ex.: Leite, Pão, Café...";

      const removeBtn = document.createElement("button");
      removeBtn.type = "button";
      removeBtn.className = "btn btn-outline-secondary";
      removeBtn.setAttribute("data-vkeeper-checklist-remove", "");
      removeBtn.textContent = "×";

      row.appendChild(checkWrap);
      row.appendChild(textInput);
      row.appendChild(removeBtn);
      wrapper.appendChild(row);
      return wrapper;
    }

    function addNewRow(focusInput) {
      const currentCount = rowsContainer.querySelectorAll("[data-vkeeper-checklist-row]").length;
      if (currentCount >= maxItems) {
        return;
      }

      const row = createRowElement();
      rowsContainer.appendChild(row);
      reindexRows();

      if (focusInput) {
        const input = row.querySelector('input[type="text"]');
        if (input instanceof HTMLInputElement) {
          input.focus();
        }
      }
    }

    addButton.addEventListener("click", function () {
      addNewRow(true);
    });

    rowsContainer.addEventListener("click", function (event) {
      const removeBtn = event.target instanceof Element
        ? event.target.closest("[data-vkeeper-checklist-remove]")
        : null;
      if (!removeBtn) {
        return;
      }

      const row = removeBtn.closest("[data-vkeeper-checklist-row]");
      if (!row) {
        return;
      }

      const allRows = rowsContainer.querySelectorAll("[data-vkeeper-checklist-row]");
      if (allRows.length <= 1) {
        const textInput = row.querySelector('input[type="text"]');
        const checkbox = row.querySelector('input[type="checkbox"]');
        if (textInput instanceof HTMLInputElement) {
          textInput.value = "";
          textInput.focus();
        }
        if (checkbox instanceof HTMLInputElement) {
          checkbox.checked = false;
        }
        return;
      }

      const focusNeighbor = row.previousElementSibling || row.nextElementSibling;
      row.remove();
      reindexRows();

      const neighborInput = focusNeighbor ? focusNeighbor.querySelector('input[type="text"]') : null;
      if (neighborInput instanceof HTMLInputElement) {
        neighborInput.focus();
      }
    });

    rowsContainer.addEventListener("keydown", function (event) {
      if (event.key !== "Enter") {
        return;
      }

      const target = event.target;
      if (!(target instanceof HTMLInputElement) || target.type !== "text") {
        return;
      }

      event.preventDefault();
      const row = target.closest("[data-vkeeper-checklist-row]");
      const nextRow = row ? row.nextElementSibling : null;
      const nextInput = nextRow ? nextRow.querySelector('input[type="text"]') : null;
      if (nextInput instanceof HTMLInputElement) {
        nextInput.focus();
      } else {
        addNewRow(true);
      }
    });

    const parentForm = editor.closest("form");
    if (parentForm) {
      parentForm.addEventListener("submit", reindexRows);
    }

    reindexRows();
  }

  function initChecklistToggle() {
    const checkboxes = document.querySelectorAll("[data-vkeeper-checklist-toggle]");
    if (checkboxes.length === 0) {
      return;
    }

    const tokenInput = document.querySelector('#vkReorderAntiforgeryForm input[name="__RequestVerificationToken"]');

    function updateChecklistCounters(noteId, isChecked) {
      const container = document.querySelector('[data-vkeeper-checklist-container="' + noteId + '"]');
      if (!container) {
        return;
      }

      const badges = document.querySelectorAll('[data-vkeeper-checklist-badge="' + noteId + '"]');
      const summary = document.querySelector('[data-vkeeper-checklist-summary="' + noteId + '"]');

      badges.forEach(function (badge) {
        const match = badge.textContent && badge.textContent.match(/\((\d+)\/(\d+)\)/);
        if (match) {
          const currentChecked = parseInt(match[1], 10);
          const total = parseInt(match[2], 10);
          const nextChecked = Math.max(0, Math.min(total, currentChecked + (isChecked ? 1 : -1)));
          badge.textContent = "Lista (" + nextChecked + "/" + total + ")";
          if (summary) {
            summary.textContent = nextChecked + " de " + total + " concluídos";
          }
        }
      });
    }

    document.addEventListener("change", async function (event) {
      const checkbox = event.target;
      if (!(checkbox instanceof HTMLInputElement) || !checkbox.hasAttribute("data-vkeeper-checklist-toggle")) {
        return;
      }

      const toggleUrl = checkbox.dataset.toggleUrl;
      const noteId = checkbox.dataset.noteId;
      const itemId = checkbox.dataset.itemId;
      const csrfToken = tokenInput instanceof HTMLInputElement ? tokenInput.value : "";

      const desiredChecked = checkbox.checked;
      const itemRow = checkbox.closest("li");

      if (!toggleUrl || !noteId || !itemId || !csrfToken) {
        checkbox.checked = !desiredChecked;
        showLiveFeedback("Não foi possível validar a segurança da ação.", true);
        return;
      }

      checkbox.disabled = true;
      if (itemRow) {
        itemRow.classList.toggle("vk-checklist-item-done", desiredChecked);
      }

      try {
        const response = await window.fetch(toggleUrl, {
          method: "POST",
          credentials: "same-origin",
          headers: {
            "Content-Type": "application/json",
            "Accept": "application/json",
            "X-Requested-With": "XMLHttpRequest",
            "RequestVerificationToken": csrfToken
          },
          body: JSON.stringify({
            noteId: noteId,
            itemId: itemId,
            isChecked: desiredChecked
          })
        });

        const contentType = response.headers.get("content-type") || "";
        const isAuthExpired = response.status === 401 || response.redirected;
        const isValidJsonSuccess = response.ok && !response.redirected && contentType.toLowerCase().includes("application/json");

        if (!isValidJsonSuccess) {
          checkbox.checked = !desiredChecked;
          if (itemRow) {
            itemRow.classList.toggle("vk-checklist-item-done", !desiredChecked);
          }
          showLiveFeedback(
            isAuthExpired
              ? "Sessão expirada. Faça login novamente."
              : "Não foi possível atualizar o item da lista.",
            true);
        } else {
          updateChecklistCounters(noteId, desiredChecked);
        }
      } catch {
        checkbox.checked = !desiredChecked;
        if (itemRow) {
          itemRow.classList.toggle("vk-checklist-item-done", !desiredChecked);
        }
        showLiveFeedback("Erro de conexão ao atualizar o item.", true);
      } finally {
        checkbox.disabled = false;
      }
    });
  }
})();
