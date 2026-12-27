# Optional community example: Libation Avalonia GUI inside Docker using jlesage/baseimage-gui.
# This is separate from the headless CLI image built by the root Dockerfile.
FROM jlesage/baseimage-gui:debian-12-v4

ARG LIBATION_VERSION=latest

ENV APP_NAME="Libation" \
    USER_UID=1000 \
    USER_GID=1000 \
    KEEP_APP_RUNNING=1 \
    DISPLAY_WIDTH=1280 \
    DISPLAY_HEIGHT=800 \
    LIBATION_CONFIG_DIR=/config/Libation

# Install GUI, X11, and helper dependencies.
RUN . /opt/base/bin/cmn-pkg \
    && trap cleanup_env EXIT \
    && init_env \
    && export DEBIAN_FRONTEND=noninteractive \
    && apt-get update && apt-get install -y --no-install-recommends \
        curl ca-certificates dbus-x11 \
        libgtk-3-0 libwebkit2gtk-4.1-0 libice6 libsm6 xterm

# Install the official Libation Chardonnay .deb package for this architecture.
RUN set -e \
    && . /opt/base/bin/cmn-pkg \
    && trap cleanup_env EXIT \
    && init_env \
    && export DEBIAN_FRONTEND=noninteractive \
    && ARCH=$(dpkg --print-architecture) \
    && if [ "$LIBATION_VERSION" = "latest" ] || [ -z "$LIBATION_VERSION" ]; then \
        RESOLVED_TAG=$(curl -fsSL -o /dev/null -w '%{url_effective}' https://github.com/LibationOrg/Libation/releases/latest | sed 's|.*/tag/||' | tr -d '[:space:]'); \
        CLEAN_TAG="${RESOLVED_TAG#v}"; \
    else \
        CLEAN_TAG="${LIBATION_VERSION#v}"; \
    fi \
    && echo "Downloading Libation v${CLEAN_TAG} (${ARCH})" \
    && curl -fsSL "https://github.com/LibationOrg/Libation/releases/download/v${CLEAN_TAG}/Libation.${CLEAN_TAG}-linux-chardonnay-${ARCH}.deb" -o /tmp/libation.deb \
    && if [ -e /sbin/sysctl ]; then mv /sbin/sysctl /sbin/sysctl.orig; fi \
    && ln -sf /bin/true /sbin/sysctl \
    && apt-get update && apt-get install -y --no-install-recommends /tmp/libation.deb \
    && rm -f /sbin/sysctl \
    && if [ -e /sbin/sysctl.orig ]; then mv /sbin/sysctl.orig /sbin/sysctl; fi \
    && rm -f /tmp/libation.deb

# Keep normal titlebars on dialogs and child windows.
RUN sed -i '/<!-- Main window/,/<\/application>/{s|<decor>no</decor>|<decor>yes</decor>|;s|<maximized>true</maximized>|<maximized>false</maximized>|;/<layer>below<\/layer>/d}' /opt/base/etc/openbox/rc.xml.template

COPY entrypoint.sh /entrypoint.sh
COPY libation-gui /usr/local/bin/libation-gui
COPY libationcli /usr/local/bin/libationcli
COPY startapp.sh /startapp.sh
RUN chmod +x /entrypoint.sh /usr/local/bin/libation-gui /usr/local/bin/libationcli /startapp.sh

ENTRYPOINT ["/entrypoint.sh"]
