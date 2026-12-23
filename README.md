# Suzuki QChord Projects

Things that work with the Suzuki QChord, primarily a reproduction QCard that can be built with completely off-the-shelf parts. These projects are under active development.

# Physical devices

## [Q-Card Multicart QMC-001](pcbs/qcard-multicart)

You can get one as long as stock lasts <a href="https://ko-fi.com/s/ca15ec594a">at my Ko-Fi shop!</a>
<br>
<a href="https://ko-fi.com/s/ca15ec594a"><img width="200" height="200" src="https://media0.giphy.com/media/ORCsWmFCkQ4KOZCWE7/200.gif"></a>


![PCB rendering](docs/img/multicart-front_proc.jpg)

A single cartridge that contains the entire Q-Card library, selectable by dip switches. The flash should be programmed prior to assembly, by concatenating the 4Mbit dumps you can find on archive.org.


## [Single Q-Card Reproduction](pcbs/qcard-single)

![PCB rendering](docs/img/rw-front.jpg)

A rewriteable reproduction QCard PCB using SMD components. The flash module uses a TSOP32 package. It can be reprogrammed after assembly with the programmer adapter below.

# [Documentation](docs/)

Including my notes and research on:

* the Q-Card hardware & connector
* the Q-Card data format
* the general MIDI sound bank in a Q-Chord

# [Software](software/)

## `qcard` for converting MIDI to Q-Card format and vice-versa, as well as utilities that assist in crafting Q-Card song cartridges

## `98bdecomp` for replacing instruments in a compiled .98b soundfont
