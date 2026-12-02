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
  });
})();
