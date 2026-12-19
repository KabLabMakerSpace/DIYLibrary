// Captures USB keyboard-wedge bursts from a barcode scanner that end in Enter
// and posts them to the kiosk. A focused field still accepts a slow, typed code.
(function () {
  var timeoutSeconds = Number(document.body.dataset.timeoutSeconds || "0");
  var returnHome = document.body.dataset.returnHome;
  if (returnHome && timeoutSeconds > 0) {
    var idleTimer = 0;
    var lastPulse = 0;
    var resetIdle = function () {
      window.clearTimeout(idleTimer);
      idleTimer = window.setTimeout(postLogout, timeoutSeconds * 1000);

      if (!document.body.dataset.holdSession) {
        return;
      }

      var now = performance.now();
      if (now - lastPulse > 10000) {
        lastPulse = now;
        var field = document.querySelector("[data-scan-form] input[name='__RequestVerificationToken']");
        fetch(document.body.dataset.pulseUrl, {
          method: "POST",
          credentials: "same-origin",
          headers: { "RequestVerificationToken": field ? field.value : "" }
        }).then(function (response) {
          if (response.status === 401) {
            postLogout();
          }
        }).catch(function () { });
      }
    };
    ["pointerdown", "keydown", "touchstart"].forEach(function (name) {
      document.addEventListener(name, resetIdle, { passive: true });
    });
    resetIdle();
  }

  function postLogout() {
    var form = document.getElementById("kiosk-logout");
    if (!form || form.dataset.submitted) {
      return;
    }
    form.dataset.submitted = "1";
    form.submit();
  }

  initGallery();

  var form = document.querySelector("[data-scan-form]");
  var input = document.querySelector("[data-scan-input]");
  if (!form || !input) {
    return;
  }

  var buffer = "";
  var lastKey = 0;
  var submitting = false;
  var burstMs = 50;

  function token() {
    var field = form.querySelector("input[name='__RequestVerificationToken']");
    return field ? field.value : "";
  }

  function submitCode(code) {
    if (!code || submitting) {
      return;
    }
    input.value = code;
    if (typeof form.requestSubmit === "function") {
      form.requestSubmit();
    } else {
      form.submit();
    }
  }

  form.addEventListener("submit", function (event) {
    if (submitting || !input.value.trim()) {
      event.preventDefault();
      return;
    }
    submitting = true;
  });

  document.addEventListener("keydown", function (event) {
    var now = performance.now();
    if (now - lastKey > burstMs) {
      buffer = "";
    }
    lastKey = now;

    if (event.key === "Enter") {
      var fromField = event.target === input;
      var code = (fromField ? input.value : buffer).trim();
      buffer = "";
      if (!code || fromField) {
        return;
      }
      event.preventDefault();
      submitCode(code);
      return;
    }

    if (event.key.length === 1 && event.target !== input) {
      buffer += event.key;
    }
  });

  function focusScan() {
    var active = document.activeElement;
    if (active && active.closest && active.closest("button, a, input, textarea, select") && active !== input) {
      return;
    }
    input.focus();
  }

  input.focus();
  document.addEventListener("pointerup", function () {
    window.setTimeout(focusScan, 0);
  });

  var kind = document.body.dataset.flashKind;
  if (kind === "success" || kind === "error") {
    try {
      var AudioCtx = window.AudioContext || window.webkitAudioContext;
      if (AudioCtx) {
        var ctx = new AudioCtx();
        var osc = ctx.createOscillator();
        var gain = ctx.createGain();
        osc.frequency.value = kind === "success" ? 880 : 196;
        gain.gain.value = 0.04;
        osc.connect(gain);
        gain.connect(ctx.destination);
        osc.start();
        osc.stop(ctx.currentTime + 0.12);
      }
    } catch (error) {
      // Visual feedback still stands if the browser blocks sound.
    }
  }

  function initGallery() {
    var gallery = document.querySelector("[data-book-gallery]");
    if (!gallery || gallery.dataset.ready === "1") {
      return;
    }
    gallery.dataset.ready = "1";
    gallery.classList.add("is-ready");

    var cards = Array.prototype.slice.call(gallery.querySelectorAll(".gallery-card"));
    var galleryTimer = 0;
    var activeId = null;
    var originX = 0;
    var originScroll = 0;
    var lastX = 0;
    var lastTime = 0;
    var velocity = 0;
    var dragged = false;
    var tracking = false;
    var momentumFrame = 0;
    var suppressClick = false;
    var threshold = 10;

    function pauseGalleryTimer() {
      window.clearInterval(galleryTimer);
      galleryTimer = 0;
    }

    function resetGalleryTimer() {
      pauseGalleryTimer();
      if (cards.length < 2) {
        return;
      }
      galleryTimer = window.setInterval(function () {
        var firstCard = cards[0];
        var cardGap = parseFloat(window.getComputedStyle(gallery).gap) || 0;
        var advance = firstCard.getBoundingClientRect().width + cardGap;
        var max = Math.max(0, gallery.scrollWidth - gallery.clientWidth);
        // Stop at the end so the last covers and the repository card show for a
        // full tick, then start over on the tick after.
        var nextLeft = gallery.scrollLeft >= max - 2 ? 0 : Math.min(gallery.scrollLeft + advance, max);
        // Instant advance. A smooth scroll of decoded covers drops frames on a Pi.
        gallery.scrollTo({ left: nextLeft, behavior: "auto" });
      }, 4000);
    }

    function cancelMomentum() {
      if (momentumFrame) {
        window.cancelAnimationFrame(momentumFrame);
        momentumFrame = 0;
      }
    }

    function glide(speed) {
      var previous = performance.now();
      function step(now) {
        var dt = Math.min(32, now - previous);
        previous = now;
        var max = Math.max(0, gallery.scrollWidth - gallery.clientWidth);
        if (Math.abs(speed) < 0.02 || max === 0) {
          momentumFrame = 0;
          resetGalleryTimer();
          return;
        }
        gallery.scrollLeft -= speed * dt;
        if (gallery.scrollLeft <= 0 || gallery.scrollLeft >= max - 1) {
          momentumFrame = 0;
          resetGalleryTimer();
          return;
        }
        speed *= Math.pow(0.94, dt / 16);
        momentumFrame = window.requestAnimationFrame(step);
      }
      momentumFrame = window.requestAnimationFrame(step);
    }

    gallery.addEventListener("pointerdown", function (event) {
      if (event.pointerType === "mouse" && event.button !== 0) {
        return;
      }
      cancelMomentum();
      pauseGalleryTimer();
      tracking = true;
      dragged = false;
      activeId = event.pointerId;
      originX = lastX = event.clientX;
      originScroll = gallery.scrollLeft;
      lastTime = event.timeStamp;
      velocity = 0;
      if (gallery.setPointerCapture) {
        gallery.setPointerCapture(event.pointerId);
      }
    });

    gallery.addEventListener("pointermove", function (event) {
      if (!tracking || event.pointerId !== activeId) {
        return;
      }
      var dx = event.clientX - originX;
      if (!dragged && Math.abs(dx) < threshold) {
        return;
      }
      dragged = true;
      gallery.classList.add("is-dragging");
      event.preventDefault();
      var dt = event.timeStamp - lastTime;
      if (dt > 0) {
        var instant = (event.clientX - lastX) / dt;
        velocity = velocity * 0.6 + instant * 0.4;
      }
      lastX = event.clientX;
      lastTime = event.timeStamp;
      gallery.scrollLeft = originScroll - dx;
    }, { passive: false });

    function finish(event) {
      if (!tracking || event.pointerId !== activeId) {
        return;
      }
      tracking = false;
      activeId = null;
      gallery.classList.remove("is-dragging");
      if (!dragged) {
        resetGalleryTimer();
        return;
      }
      suppressClick = true;
      if (Math.abs(velocity) < 0.05) {
        resetGalleryTimer();
        return;
      }
      glide(velocity);
    }

    gallery.addEventListener("pointerup", finish);
    gallery.addEventListener("pointercancel", function (event) {
      suppressClick = false;
      finish(event);
    });

    gallery.addEventListener("click", function (event) {
      if (!suppressClick) {
        return;
      }
      suppressClick = false;
      event.preventDefault();
      event.stopPropagation();
    }, true);

    gallery.addEventListener("dragstart", function (event) {
      event.preventDefault();
    });

    document.addEventListener("visibilitychange", function () {
      if (document.hidden) {
        pauseGalleryTimer();
        cancelMomentum();
      } else if (!tracking) {
        resetGalleryTimer();
      }
    });

    resetGalleryTimer();
  }
})();
