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

  const submitButtons = form.querySelectorAll('button[type="submit"], input[type="submit"]');
  submitButtons.forEach(function (button) {
    if (!button.disabled) {
      button.dataset.vkeeperDisabled = "true";
      button.disabled = true;
    }
  });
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
