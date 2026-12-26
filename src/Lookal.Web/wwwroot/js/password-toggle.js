(function () {
    "use strict";

    document.querySelectorAll("[data-password-toggle]").forEach(function (button) {
        var wrap = button.closest(".input-wrap");
        var input = wrap ? wrap.querySelector("input") : null;
        var showIcon = button.querySelector(".icon-show");
        var hideIcon = button.querySelector(".icon-hide");

        if (!input) {
            return;
        }

        button.addEventListener("click", function () {
            var isHidden = input.type === "password";

            input.type = isHidden ? "text" : "password";
            button.setAttribute("aria-label", isHidden ? "Hide password" : "Show password");
            showIcon.style.display = isHidden ? "none" : "";
            hideIcon.style.display = isHidden ? "" : "none";
        });
    });
})();