# act's runner image for this repository: catthehacker/ubuntu:act-latest plus libicu, which GitHub's ubuntu-latest has.
# Without it every dotnet command aborts; in invariant mode the tests that depend on cultures fail.
# Build it once, and again after changing this file, before running act:
#   docker build -t moretuspdf-act .github/act
FROM catthehacker/ubuntu:act-latest
RUN apt-get update && apt-get install -y --no-install-recommends libicu-dev && rm -rf /var/lib/apt/lists/*
