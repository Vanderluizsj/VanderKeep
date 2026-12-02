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
    const quickTrigger = document.querySelector("[data-vkeeper-quick-open]");
    const quickFormWrap = document.querySelector("[data-vkeeper-quick-form]");
    const quickClose = document.querySelector("[data-vkeeper-quick-close]");

    if (quickTrigger && quickFormWrap) {
      const openQuickNote = function () {
        quickTrigger.classList.add("d-none");
        quickFormWrap.classList.remove("d-none");
        const titleInput = quickFormWrap.querySelector('input[name="Title"]');
        if (titleInput instanceof HTMLInputElement) {
          titleInput.focus();
        }
      };

      const closeQuickNote = function () {
        quickFormWrap.classList.add("d-none");
        quickTrigger.classList.remove("d-none");
        if (quickTrigger instanceof HTMLElement) {
          quickTrigger.focus();
        }
      };

      quickTrigger.addEventListener("click", openQuickNote);
      quickTrigger.addEventListener("keydown", function (event) {
        if (event.key === "Enter" || event.key === " ") {
          event.preventDefault();
          openQuickNote();
        }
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
  });

  function initNoteReordering() {
    const grids = document.querySelectorAll('[data-vkeeper-sortable="true"]');
    if (grids.length === 0) {
      return;
    }

    const tokenInput = document.querySelector('#vkReorderAntiforgeryForm input[name="__RequestVerificationToken"]');
    const feedbackEl = document.querySelector("[data-vkeeper-reorder-feedback]");
    let feedbackTimer = null;

    function showFeedback(message, isError) {
      if (!feedbackEl) {
        return;
      }

      feedbackEl.textContent = message;
      feedbackEl.classList.toggle("text-danger", Boolean(isError));
      feedbackEl.classList.toggle("text-success", !isError);

      if (feedbackTimer) {
        window.clearTimeout(feedbackTimer);
      }

      if (message) {
        feedbackTimer = window.setTimeout(function () {
          feedbackEl.textContent = "";
          feedbackEl.classList.remove("text-danger", "text-success");
        }, 2500);
      }
    }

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
          showFeedback("Não foi possível validar a segurança da ordenação.", true);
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
            showFeedback(
              isAuthExpired
                ? "Sessão expirada. Faça login novamente."
                : "Não foi possível salvar a nova ordem.",
              true);
          } else {
            lastCommittedSnapshot = sentSnapshot;
            lastCommittedIds = sentIds;
            showFeedback("Ordem salva.", false);
          }
        } catch {
          if (!pendingSave) {
            restoreOrder(grid, lastCommittedSnapshot, lastFocusedNoteId);
          }
          showFeedback("Erro de conexão ao salvar a ordem.", true);
        } finally {
          inFlight = false;
          if (pendingSave) {
            flushSave();
          }
        }
      }

      grid.addEventListener("dragstart", function (event) {
        const target = event.target instanceof Element ? event.target : null;
        if (!target) {
          return;
        }

        if (target.closest(".note-card-actions, input, textarea, select, button:not([data-vkeeper-drag-handle])")) {
          event.preventDefault();
          return;
        }

        const item = target.closest("[data-vkeeper-note-id]");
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
})();
